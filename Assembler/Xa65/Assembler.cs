using System.Globalization;
using System.Text;

namespace Xa65;

/// <summary>
/// Thrown when the assembler encounters invalid source.
/// </summary>
public sealed class AssemblerException : Exception
{
    public int LineNumber { get; }

    public AssemblerException(string message, int lineNumber)
        : base($"Line {lineNumber}: {message}")
    {
        LineNumber = lineNumber;
    }
}

/// <summary>
/// A minimal, xa65-inspired single-source two-pass assembler for the NMOS 6502.
/// Supports labels, standard addressing modes, numeric/character/string
/// literals, simple expressions and a small set of directives:
/// <c>.org</c>/<c>*=</c>, <c>label = expr</c>/<c>.equ</c>, <c>.byte</c>/<c>.db</c>,
/// <c>.word</c>/<c>.dw</c>, <c>.text</c>/<c>.asc</c>, <c>.global</c>/<c>.export</c>,
/// <c>.extern</c>/<c>.import</c> and <c>.end</c>.
/// Macros, segments and conditional assembly are not supported.
/// </summary>
public sealed class Assembler
{
    private enum OperandCategory
    {
        None,
        Accumulator,
        Immediate,
        Indirect,
        IndirectX,
        IndirectY,
        IndexedX,
        IndexedY,
        Direct,
        Relative,
    }

    private sealed class ParsedLine
    {
        public int LineNumber;
        public string? Label;
        public string? Directive;
        public string? Mnemonic;
        public string? OperandText;
        public int Address;
        public AddressingMode? ChosenMode;
        public int Length;
    }

    private static readonly string[] RelativeBranches = ["BPL", "BMI", "BVC", "BVS", "BCC", "BCS", "BNE", "BEQ"];

    private readonly Dictionary<string, int> _symbols = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _exportedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _externNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Relocation> _relocations = [];
    private int _address;

    private readonly StringBuilder _generatedSource = new();

    /// <summary>
    /// Appends one line of generated assembly source. Used by the fluent
    /// mnemonic extension methods in <see cref="Instructions"/> to build a
    /// program programmatically instead of writing it as text by hand.
    /// </summary>
    public Assembler Emit(string line)
    {
        _generatedSource.AppendLine(line);
        return this;
    }

    /// <summary>Appends a label definition. Used by the fluent instruction extension methods.</summary>
    public Assembler Label(string name) => Emit($"{name}:");

    /// <summary>
    /// Assembles the source accumulated so far through <see cref="Emit"/> and
    /// the mnemonic extension methods in <see cref="Instructions"/>.
    /// </summary>
    public ObjectModule Build(int originAddress = 0) => Assemble(_generatedSource.ToString(), originAddress);

    /// Assembles the given source text into an <see cref="ObjectModule"/>.
    /// </summary>
    /// <param name="source">The assembly source code.</param>
    /// <param name="originAddress">The address assembly starts at if the source contains no <c>.org</c>.</param>
    public ObjectModule Assemble(string source, int originAddress = 0)
    {
        _symbols.Clear();
        _exportedNames.Clear();
        _externNames.Clear();
        _relocations.Clear();

        string[] rawLines = source.Replace("\r\n", "\n").Split('\n');
        var parsedLines = new List<ParsedLine>();

        // Pass 1: parse each line, assign addresses and sizes.
        _address = originAddress;
        for (int i = 0; i < rawLines.Length; i++)
        {
            int lineNumber = i + 1;
            ParsedLine? parsed = ParseLine(rawLines[i], lineNumber);
            if (parsed is null)
            {
                continue;
            }

            ProcessLinePass1(parsed);
            parsedLines.Add(parsed);

            if (string.Equals(parsed.Directive, ".end", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        // Pass 2: now all labels are known, emit bytes.
        var output = new List<byte>();
        _address = originAddress;
        var startAddress = originAddress;
        bool originSeen = false;

        foreach (ParsedLine parsed in parsedLines)
        {
            if (IsOrgDirective(parsed) && !originSeen)
            {
                startAddress = EvaluateNow(parsed.OperandText!, parsed.LineNumber);
                originSeen = true;
            }

            EmitLinePass2(parsed, output);
        }

        var allSymbols = new Dictionary<string, int>(_symbols, StringComparer.OrdinalIgnoreCase);
        var exported = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in _exportedNames)
        {
            if (allSymbols.TryGetValue(name, out int value))
            {
                exported[name] = value;
            }
        }

        return new ObjectModule
        {
            OriginAddress = startAddress,
            Bytes = output.ToArray(),
            ExportedSymbols = exported,
            AllSymbols = allSymbols,
            Relocations = _relocations.ToArray(),
        };
    }

    private static bool IsOrgDirective(ParsedLine parsed) =>
        parsed.Directive is not null && (parsed.Directive == "*=" || parsed.Directive.Equals(".org", StringComparison.OrdinalIgnoreCase));

    private void ProcessLinePass1(ParsedLine parsed)
    {
        if (parsed.Directive == "=" || (parsed.Directive?.Equals(".equ", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            if (parsed.Label is null)
            {
                throw new AssemblerException("'=' / .equ requires a label", parsed.LineNumber);
            }

            _symbols[parsed.Label] = EvaluateNow(parsed.OperandText ?? string.Empty, parsed.LineNumber);
            parsed.Address = _address;
            return;
        }

        if (parsed.Label is not null)
        {
            _symbols[parsed.Label] = _address;
        }

        parsed.Address = _address;

        if (parsed.Directive is not null)
        {
            if (IsOrgDirective(parsed))
            {
                _address = EvaluateNow(parsed.OperandText ?? string.Empty, parsed.LineNumber);
                parsed.Address = _address;
                return;
            }

            if (parsed.Directive.Equals(".byte", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".db", StringComparison.OrdinalIgnoreCase))
            {
                int count = SplitItems(parsed.OperandText ?? string.Empty).Count;
                parsed.Length = count;
                _address += count;
                return;
            }

            if (parsed.Directive.Equals(".word", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".dw", StringComparison.OrdinalIgnoreCase))
            {
                int count = SplitItems(parsed.OperandText ?? string.Empty).Count;
                parsed.Length = count * 2;
                _address += count * 2;
                return;
            }

            if (parsed.Directive.Equals(".text", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".asc", StringComparison.OrdinalIgnoreCase))
            {
                parsed.Length = ExtractStringLiteral(parsed.OperandText ?? string.Empty, parsed.LineNumber).Length;
                _address += parsed.Length;
                return;
            }

            if (parsed.Directive.Equals(".global", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".export", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".globl", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string name in SplitItems(parsed.OperandText ?? string.Empty))
                {
                    _exportedNames.Add(name.Trim());
                }

                return;
            }

            if (parsed.Directive.Equals(".extern", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".import", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string name in SplitItems(parsed.OperandText ?? string.Empty))
                {
                    _externNames.Add(name.Trim());
                }

                return;
            }

            if (parsed.Directive.Equals(".end", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            throw new AssemblerException($"Unknown directive '{parsed.Directive}'", parsed.LineNumber);
        }

        if (parsed.Mnemonic is not null)
        {
            (OperandCategory category, string expr) = CategorizeOperand(parsed.Mnemonic, parsed.OperandText ?? string.Empty, parsed.LineNumber);
            int? value = category is OperandCategory.Direct or OperandCategory.IndexedX or OperandCategory.IndexedY
                ? TryEvaluateForSizing(expr, parsed.LineNumber)
                : null;
            AddressingMode mode = ResolveMode(parsed.Mnemonic, category, value, parsed.LineNumber);
            if (!OpcodeTable.TryGetOpcode(parsed.Mnemonic, mode, out OpcodeEntry entry))
            {
                throw new AssemblerException($"Addressing mode {mode} not supported for '{parsed.Mnemonic}'", parsed.LineNumber);
            }

            parsed.ChosenMode = mode;
            parsed.Length = entry.Length;
            parsed.OperandText = expr;
            _address += entry.Length;
        }
    }

    private void EmitLinePass2(ParsedLine parsed, List<byte> output)
    {
        if (parsed.Directive == "=" || (parsed.Directive?.Equals(".equ", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return;
        }

        if (parsed.Directive is not null)
        {
            if (IsOrgDirective(parsed))
            {
                return;
            }

            if (parsed.Directive.Equals(".byte", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".db", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string item in SplitItems(parsed.OperandText ?? string.Empty))
                {
                    EmitValue(item.Trim(), 1, parsed.LineNumber, output);
                }

                return;
            }

            if (parsed.Directive.Equals(".word", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".dw", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string item in SplitItems(parsed.OperandText ?? string.Empty))
                {
                    EmitValue(item.Trim(), 2, parsed.LineNumber, output);
                }

                return;
            }

            if (parsed.Directive.Equals(".text", StringComparison.OrdinalIgnoreCase) ||
                parsed.Directive.Equals(".asc", StringComparison.OrdinalIgnoreCase))
            {
                string text = ExtractStringLiteral(parsed.OperandText ?? string.Empty, parsed.LineNumber);
                foreach (char c in text)
                {
                    output.Add((byte)c);
                }

                return;
            }

            // .global/.export/.extern/.import/.end emit nothing.
            return;
        }

        if (parsed.Mnemonic is not null && parsed.ChosenMode.HasValue)
        {
            OpcodeTable.TryGetOpcode(parsed.Mnemonic, parsed.ChosenMode.Value, out OpcodeEntry entry);
            output.Add(entry.Opcode);

            int operandBytes = entry.Length - 1;
            if (operandBytes == 0)
            {
                return;
            }

            if (parsed.ChosenMode.Value == AddressingMode.Relative)
            {
                int targetAddress;
                try
                {
                    targetAddress = Evaluate(parsed.OperandText ?? string.Empty);
                    int nextInstructionAddress = parsed.Address + entry.Length;
                    int offset = targetAddress - nextInstructionAddress;
                    if (offset is < -128 or > 127)
                    {
                        throw new AssemblerException($"Branch target out of range for '{parsed.Mnemonic}'", parsed.LineNumber);
                    }

                    output.Add(unchecked((byte)offset));
                }
                catch (UnresolvedSymbolException ex)
                {
                    if (!_externNames.Contains(ex.SymbolName))
                    {
                        throw new AssemblerException($"Undefined symbol '{ex.SymbolName}'", parsed.LineNumber);
                    }

                    output.Add(0);
                    _relocations.Add(new Relocation { Offset = output.Count - 1, SymbolName = ex.SymbolName, Size = 1, IsRelative = true });
                }

                return;
            }

            EmitValue(parsed.OperandText ?? string.Empty, operandBytes, parsed.LineNumber, output);
        }
    }

    private void EmitValue(string expr, int size, int lineNumber, List<byte> output)
    {
        try
        {
            int value = Evaluate(expr);
            if (size == 1)
            {
                output.Add((byte)(value & 0xFF));
            }
            else
            {
                output.Add((byte)(value & 0xFF));
                output.Add((byte)((value >> 8) & 0xFF));
            }
        }
        catch (UnresolvedSymbolException ex)
        {
            if (!_externNames.Contains(ex.SymbolName))
            {
                throw new AssemblerException($"Undefined symbol '{ex.SymbolName}'", lineNumber);
            }

            int offset = output.Count;
            for (int i = 0; i < size; i++)
            {
                output.Add(0);
            }

            _relocations.Add(new Relocation { Offset = offset, SymbolName = ex.SymbolName, Size = size });
        }
    }

    private int EvaluateNow(string expr, int lineNumber)
    {
        try
        {
            return Evaluate(expr);
        }
        catch (UnresolvedSymbolException ex)
        {
            throw new AssemblerException($"Undefined symbol '{ex.SymbolName}'", lineNumber);
        }
    }

    private int? TryEvaluateForSizing(string expr, int lineNumber)
    {
        try
        {
            return Evaluate(expr);
        }
        catch (UnresolvedSymbolException)
        {
            return null;
        }
    }

    private int Evaluate(string expr)
    {
        var evaluator = new ExpressionEvaluator(_symbols, () => _address);
        return evaluator.Evaluate(expr);
    }

    private AddressingMode ResolveMode(string mnemonic, OperandCategory category, int? value, int lineNumber)
    {
        bool preferShort = value is >= 0 and <= 0xFF;

        switch (category)
        {
            case OperandCategory.None:
                return AddressingMode.Implied;
            case OperandCategory.Accumulator:
                return AddressingMode.Accumulator;
            case OperandCategory.Immediate:
                return AddressingMode.Immediate;
            case OperandCategory.Indirect:
                return AddressingMode.Indirect;
            case OperandCategory.IndirectX:
                return AddressingMode.IndirectX;
            case OperandCategory.IndirectY:
                return AddressingMode.IndirectY;
            case OperandCategory.Relative:
                return AddressingMode.Relative;
            case OperandCategory.Direct:
                if (preferShort && OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.ZeroPage, out _))
                {
                    return AddressingMode.ZeroPage;
                }

                if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.Absolute, out _))
                {
                    return AddressingMode.Absolute;
                }

                if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.ZeroPage, out _))
                {
                    return AddressingMode.ZeroPage;
                }

                break;
            case OperandCategory.IndexedX:
                if (preferShort && OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.ZeroPageX, out _))
                {
                    return AddressingMode.ZeroPageX;
                }

                if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.AbsoluteX, out _))
                {
                    return AddressingMode.AbsoluteX;
                }

                if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.ZeroPageX, out _))
                {
                    return AddressingMode.ZeroPageX;
                }

                break;
            case OperandCategory.IndexedY:
                if (preferShort && OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.ZeroPageY, out _))
                {
                    return AddressingMode.ZeroPageY;
                }

                if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.AbsoluteY, out _))
                {
                    return AddressingMode.AbsoluteY;
                }

                if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.ZeroPageY, out _))
                {
                    return AddressingMode.ZeroPageY;
                }

                break;
        }

        throw new AssemblerException($"No addressing mode found for '{mnemonic}'", lineNumber);
    }

    private (OperandCategory Category, string Expr) CategorizeOperand(string mnemonic, string operand, int lineNumber)
    {
        operand = operand.Trim();

        if (operand.Length == 0)
        {
            if (OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.Accumulator, out _))
            {
                return (OperandCategory.Accumulator, string.Empty);
            }

            return (OperandCategory.None, string.Empty);
        }

        if (operand.Equals("A", StringComparison.OrdinalIgnoreCase) &&
            OpcodeTable.TryGetOpcode(mnemonic, AddressingMode.Accumulator, out _))
        {
            return (OperandCategory.Accumulator, string.Empty);
        }

        if (operand[0] == '#')
        {
            return (OperandCategory.Immediate, operand[1..].Trim());
        }

        if (operand[0] == '(')
        {
            int close = operand.IndexOf(')');
            if (close < 0)
            {
                throw new AssemblerException($"Unmatched '(' in operand '{operand}'", lineNumber);
            }

            string inner = operand[1..close].Trim();
            string after = operand[(close + 1)..].Trim();

            if (after.Length > 0)
            {
                string afterNoComma = after.TrimStart(',').Trim();
                if (afterNoComma.Equals("Y", StringComparison.OrdinalIgnoreCase))
                {
                    return (OperandCategory.IndirectY, inner);
                }

                throw new AssemblerException($"Invalid indirect operand '{operand}'", lineNumber);
            }

            if (inner.EndsWith(",X", StringComparison.OrdinalIgnoreCase) || inner.EndsWith(", X", StringComparison.OrdinalIgnoreCase))
            {
                string innerExpr = inner[..inner.LastIndexOf(',')].Trim();
                return (OperandCategory.IndirectX, innerExpr);
            }

            return (OperandCategory.Indirect, inner);
        }

        int lastComma = operand.LastIndexOf(',');
        if (lastComma >= 0)
        {
            string suffix = operand[(lastComma + 1)..].Trim();
            string expr = operand[..lastComma].Trim();
            if (suffix.Equals("X", StringComparison.OrdinalIgnoreCase))
            {
                return (OperandCategory.IndexedX, expr);
            }

            if (suffix.Equals("Y", StringComparison.OrdinalIgnoreCase))
            {
                return (OperandCategory.IndexedY, expr);
            }

            throw new AssemblerException($"Invalid indexed operand '{operand}'", lineNumber);
        }

        if (Array.IndexOf(RelativeBranches, mnemonic.ToUpperInvariant()) >= 0)
        {
            return (OperandCategory.Relative, operand);
        }

        return (OperandCategory.Direct, operand);
    }

    private static List<string> SplitItems(string text)
    {
        var items = new List<string>();
        int depth = 0;
        bool inString = false;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                inString = !inString;
            }
            else if (!inString && c == '(')
            {
                depth++;
            }
            else if (!inString && c == ')')
            {
                depth--;
            }
            else if (!inString && depth == 0 && c == ',')
            {
                items.Add(text[start..i]);
                start = i + 1;
            }
        }

        string last = text[start..].Trim();
        if (last.Length > 0 || items.Count > 0)
        {
            items.Add(last);
        }

        return items.Where(s => s.Trim().Length > 0).ToList();
    }

    private static string ExtractStringLiteral(string operand, int lineNumber)
    {
        operand = operand.Trim();
        if (operand.Length < 2 || operand[0] != '"' || operand[^1] != '"')
        {
            throw new AssemblerException($"Expected quoted string in '.text'/'.asc' operand '{operand}'", lineNumber);
        }

        return operand[1..^1];
    }

    private static readonly HashSet<string> DirectiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".org", ".equ", ".byte", ".db", ".word", ".dw", ".text", ".asc",
        ".end", ".global", ".export", ".globl", ".extern", ".import",
    };

    private static bool IsDirective(string word) => word.StartsWith('.') && DirectiveNames.Contains(word);

    private static ParsedLine? ParseLine(string rawLine, int lineNumber)
    {
        string line = StripComment(rawLine);
        bool hasLeadingWhitespace = line.Length > 0 && char.IsWhiteSpace(line[0]);
        string trimmed = line.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed[0] == '*')
        {
            string rest = trimmed[1..].TrimStart();
            if (rest.Length == 0 || rest[0] != '=')
            {
                throw new AssemblerException($"Expected '=' after '*' in '{trimmed}'", lineNumber);
            }

            return new ParsedLine
            {
                LineNumber = lineNumber,
                Directive = "*=",
                OperandText = rest[1..].Trim(),
            };
        }

        (string firstWord, string afterFirst) = SplitFirstWord(trimmed);
        string? label = null;
        string rest2 = trimmed;

        if (firstWord.EndsWith(':'))
        {
            label = firstWord[..^1];
            rest2 = afterFirst.TrimStart();
        }
        else if (!hasLeadingWhitespace && !IsDirective(firstWord) && !OpcodeTable.IsKnownMnemonic(firstWord))
        {
            label = firstWord;
            rest2 = afterFirst.TrimStart();
        }

        if (rest2.Length == 0)
        {
            return new ParsedLine { LineNumber = lineNumber, Label = label };
        }

        (string second, string operandText) = SplitFirstWord(rest2);
        operandText = operandText.Trim();

        if (second == "=")
        {
            return new ParsedLine { LineNumber = lineNumber, Label = label, Directive = "=", OperandText = operandText };
        }

        if (second.StartsWith('.'))
        {
            if (!IsDirective(second))
            {
                throw new AssemblerException($"Unknown directive '{second}'", lineNumber);
            }

            return new ParsedLine { LineNumber = lineNumber, Label = label, Directive = second, OperandText = operandText };
        }

        if (OpcodeTable.IsKnownMnemonic(second))
        {
            return new ParsedLine { LineNumber = lineNumber, Label = label, Mnemonic = second.ToUpperInvariant(), OperandText = operandText };
        }

        throw new AssemblerException($"Unknown mnemonic or directive '{second}'", lineNumber);
    }

    private static string StripComment(string line)
    {
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                inString = !inString;
            }
            else if (!inString && c == ';')
            {
                return line[..i];
            }
        }

        return line;
    }

    private static (string First, string Remainder) SplitFirstWord(string s)
    {
        int i = 0;
        while (i < s.Length && !char.IsWhiteSpace(s[i]))
        {
            i++;
        }

        return (s[..i], i < s.Length ? s[i..] : string.Empty);
    }
}
