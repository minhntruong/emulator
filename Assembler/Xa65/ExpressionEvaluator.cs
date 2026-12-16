namespace Xa65;

/// <summary>
/// Thrown by <see cref="ExpressionEvaluator"/> when an expression references
/// a symbol that is not yet known (e.g. a forward reference during pass 1).
/// </summary>
public sealed class UnresolvedSymbolException(string symbolName) : Exception($"Undefined symbol '{symbolName}'")
{
    public string SymbolName { get; } = symbolName;
}

/// <summary>
/// Evaluates simple numeric expressions used in operands and directives.
/// Supports decimal numbers, $hex, 0xhex, %binary, 'c' character literals,
/// the current-address symbol '*', named symbols, parentheses and the
/// binary operators + - * / and bitwise &amp; | ^, plus unary +/-.
/// </summary>
public sealed class ExpressionEvaluator(IReadOnlyDictionary<string, int> symbols, Func<int> currentAddress)
{
    private string _text = string.Empty;
    private int _pos;

    public int Evaluate(string expression)
    {
        _text = expression;
        _pos = 0;
        int value = ParseExpression();
        SkipWhitespace();
        if (_pos < _text.Length)
        {
            throw new FormatException($"Unexpected character '{_text[_pos]}' in expression '{expression}'");
        }

        return value;
    }

    private int ParseExpression() => ParseBitwise();

    private int ParseBitwise()
    {
        int left = ParseAdditive();
        while (true)
        {
            SkipWhitespace();
            if (Peek() is '&' or '|' or '^')
            {
                char op = Next();
                int right = ParseAdditive();
                left = op switch
                {
                    '&' => left & right,
                    '|' => left | right,
                    '^' => left ^ right,
                    _ => throw new InvalidOperationException(),
                };
            }
            else
            {
                return left;
            }
        }
    }

    private int ParseAdditive()
    {
        int left = ParseMultiplicative();
        while (true)
        {
            SkipWhitespace();
            if (Peek() is '+' or '-')
            {
                char op = Next();
                int right = ParseMultiplicative();
                left = op == '+' ? left + right : left - right;
            }
            else
            {
                return left;
            }
        }
    }

    private int ParseMultiplicative()
    {
        int left = ParseUnary();
        while (true)
        {
            SkipWhitespace();
            if (Peek() is '*' or '/')
            {
                char op = Next();
                int right = ParseUnary();
                left = op == '*' ? left * right : left / right;
            }
            else
            {
                return left;
            }
        }
    }

    private int ParseUnary()
    {
        SkipWhitespace();
        if (Peek() == '-')
        {
            Next();
            return -ParseUnary();
        }

        if (Peek() == '+')
        {
            Next();
            return ParseUnary();
        }

        if (Peek() == '<')
        {
            Next();
            return ParseUnary() & 0xFF;
        }

        if (Peek() == '>')
        {
            Next();
            return (ParseUnary() >> 8) & 0xFF;
        }

        return ParsePrimary();
    }

    private int ParsePrimary()
    {
        SkipWhitespace();
        char c = Peek();

        if (c == '(')
        {
            Next();
            int value = ParseExpression();
            SkipWhitespace();
            if (Peek() != ')')
            {
                throw new FormatException($"Expected ')' in expression '{_text}'");
            }

            Next();
            return value;
        }

        if (c == '*')
        {
            Next();
            return currentAddress();
        }

        if (c == '$')
        {
            Next();
            return ReadHex();
        }

        if (c == '%')
        {
            Next();
            return ReadBinary();
        }

        if (c == '\'')
        {
            Next();
            char ch = Next();
            if (Peek() == '\'')
            {
                Next();
            }

            return ch;
        }

        if (char.IsDigit(c))
        {
            if (c == '0' && (Peek(1) is 'x' or 'X'))
            {
                Next();
                Next();
                return ReadHex();
            }

            return ReadDecimal();
        }

        if (char.IsLetter(c) || c == '_' || c == '.')
        {
            string name = ReadIdentifier();
            if (symbols.TryGetValue(name, out int value))
            {
                return value;
            }

            throw new UnresolvedSymbolException(name);
        }

        throw new FormatException($"Unexpected character '{c}' in expression '{_text}'");
    }

    private int ReadHex()
    {
        int start = _pos;
        while (_pos < _text.Length && Uri.IsHexDigit(_text[_pos]))
        {
            _pos++;
        }

        if (_pos == start)
        {
            throw new FormatException($"Expected hex digits in expression '{_text}'");
        }

        return Convert.ToInt32(_text[start.._pos], 16);
    }

    private int ReadBinary()
    {
        int start = _pos;
        while (_pos < _text.Length && (_text[_pos] is '0' or '1'))
        {
            _pos++;
        }

        if (_pos == start)
        {
            throw new FormatException($"Expected binary digits in expression '{_text}'");
        }

        return Convert.ToInt32(_text[start.._pos], 2);
    }

    private int ReadDecimal()
    {
        int start = _pos;
        while (_pos < _text.Length && char.IsDigit(_text[_pos]))
        {
            _pos++;
        }

        return int.Parse(_text[start.._pos]);
    }

    private string ReadIdentifier()
    {
        int start = _pos;
        while (_pos < _text.Length && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] is '_' or '.'))
        {
            _pos++;
        }

        return _text[start.._pos];
    }

    private void SkipWhitespace()
    {
        while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
        {
            _pos++;
        }
    }

    private char Peek(int offset = 0) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

    private char Next() => _text[_pos++];
}
