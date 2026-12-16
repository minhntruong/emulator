namespace FluentAssembler;

/// <summary>
/// A 6502 disassembler with the same interface and output format as <c>Nmos6502.Disassembler</c>,
/// so FluentAssembler output can be checked without a reference to the CPU project.
/// Undocumented opcodes use the names 64doc gives them.
/// </summary>
public static class Disassembler
{
    /// <summary>Disassembles one instruction at <paramref name="address"/>. Reads memory with
    /// <paramref name="peek"/>, which should have no side effects.</summary>
    public static string Disassemble(Func<ushort, byte> peek, ushort address, out int length)
    {
        var (mnemonic, mode) = Table[peek(address)];
        length = Length(mode);
        byte lo = peek((ushort)(address + 1));
        byte hi = peek((ushort)(address + 2));
        ushort word = (ushort)(lo | hi << 8);
        string operand = mode switch
        {
            Mode.Implied => "",
            Mode.Accumulator => " A",
            Mode.Immediate => $" #${lo:X2}",
            Mode.ZeroPage => $" ${lo:X2}",
            Mode.ZeroPageX => $" ${lo:X2},X",
            Mode.ZeroPageY => $" ${lo:X2},Y",
            Mode.Absolute => $" ${word:X4}",
            Mode.AbsoluteX => $" ${word:X4},X",
            Mode.AbsoluteY => $" ${word:X4},Y",
            Mode.Indirect => $" (${word:X4})",
            Mode.IndirectX => $" (${lo:X2},X)",
            Mode.IndirectY => $" (${lo:X2}),Y",
            Mode.Relative => $" ${(ushort)(address + 2 + (sbyte)lo):X4}",
            _ => "",
        };
        return mnemonic + operand;
    }

    /// <summary>Disassembles <paramref name="image"/>, an assembled program loaded at
    /// <paramref name="origin"/>, one line per instruction: address, bytes, then the instruction.
    /// Bytes past the end of the image read as zero.</summary>
    public static IEnumerable<string> Disassemble(byte[] image, ushort origin)
    {
        byte Peek(ushort a) => (ushort)(a - origin) < image.Length ? image[(ushort)(a - origin)] : (byte)0;

        for (int offset = 0; offset < image.Length;)
        {
            ushort at = (ushort)(origin + offset);
            string text = Disassemble(Peek, at, out int length);
            string bytes = string.Join(' ', Enumerable.Range(0, length).Select(i => $"{Peek((ushort)(at + i)):X2}"));
            yield return $"{at:X4}  {bytes,-8}  {text}";
            offset += length;
        }
    }

    private enum Mode : byte
    {
        Implied, Accumulator, Immediate, ZeroPage, ZeroPageX, ZeroPageY,
        Absolute, AbsoluteX, AbsoluteY, Indirect, IndirectX, IndirectY, Relative,
    }

    private static int Length(Mode mode) => mode switch
    {
        Mode.Implied or Mode.Accumulator => 1,
        Mode.Absolute or Mode.AbsoluteX or Mode.AbsoluteY or Mode.Indirect => 3,
        _ => 2,
    };

    private static readonly (string Mnemonic, Mode Mode)[] Table = Build();

    private static (string, Mode)[] Build()
    {
        // Rows are the high nybble, columns the low one. Same layout as Nmos6502's opcode table.
        string[] rows =
        [
            "BRK imp|ORA izx|JAM imp|SLO izx|NOP zp |ORA zp |ASL zp |SLO zp |PHP imp|ORA imm|ASL acc|ANC imm|NOP abs|ORA abs|ASL abs|SLO abs",
            "BPL rel|ORA izy|JAM imp|SLO izy|NOP zpx|ORA zpx|ASL zpx|SLO zpx|CLC imp|ORA aby|NOP imp|SLO aby|NOP abx|ORA abx|ASL abx|SLO abx",
            "JSR abs|AND izx|JAM imp|RLA izx|BIT zp |AND zp |ROL zp |RLA zp |PLP imp|AND imm|ROL acc|ANC imm|BIT abs|AND abs|ROL abs|RLA abs",
            "BMI rel|AND izy|JAM imp|RLA izy|NOP zpx|AND zpx|ROL zpx|RLA zpx|SEC imp|AND aby|NOP imp|RLA aby|NOP abx|AND abx|ROL abx|RLA abx",
            "RTI imp|EOR izx|JAM imp|SRE izx|NOP zp |EOR zp |LSR zp |SRE zp |PHA imp|EOR imm|LSR acc|ASR imm|JMP abs|EOR abs|LSR abs|SRE abs",
            "BVC rel|EOR izy|JAM imp|SRE izy|NOP zpx|EOR zpx|LSR zpx|SRE zpx|CLI imp|EOR aby|NOP imp|SRE aby|NOP abx|EOR abx|LSR abx|SRE abx",
            "RTS imp|ADC izx|JAM imp|RRA izx|NOP zp |ADC zp |ROR zp |RRA zp |PLA imp|ADC imm|ROR acc|ARR imm|JMP ind|ADC abs|ROR abs|RRA abs",
            "BVS rel|ADC izy|JAM imp|RRA izy|NOP zpx|ADC zpx|ROR zpx|RRA zpx|SEI imp|ADC aby|NOP imp|RRA aby|NOP abx|ADC abx|ROR abx|RRA abx",
            "NOP imm|STA izx|NOP imm|SAX izx|STY zp |STA zp |STX zp |SAX zp |DEY imp|NOP imm|TXA imp|ANE imm|STY abs|STA abs|STX abs|SAX abs",
            "BCC rel|STA izy|JAM imp|SHA izy|STY zpx|STA zpx|STX zpy|SAX zpy|TYA imp|STA aby|TXS imp|SHS aby|SHY abx|STA abx|SHX aby|SHA aby",
            "LDY imm|LDA izx|LDX imm|LAX izx|LDY zp |LDA zp |LDX zp |LAX zp |TAY imp|LDA imm|TAX imp|LXA imm|LDY abs|LDA abs|LDX abs|LAX abs",
            "BCS rel|LDA izy|JAM imp|LAX izy|LDY zpx|LDA zpx|LDX zpy|LAX zpy|CLV imp|LDA aby|TSX imp|LAS aby|LDY abx|LDA abx|LDX aby|LAX aby",
            "CPY imm|CMP izx|NOP imm|DCP izx|CPY zp |CMP zp |DEC zp |DCP zp |INY imp|CMP imm|DEX imp|SBX imm|CPY abs|CMP abs|DEC abs|DCP abs",
            "BNE rel|CMP izy|JAM imp|DCP izy|NOP zpx|CMP zpx|DEC zpx|DCP zpx|CLD imp|CMP aby|NOP imp|DCP aby|NOP abx|CMP abx|DEC abx|DCP abx",
            "CPX imm|SBC izx|NOP imm|ISB izx|CPX zp |SBC zp |INC zp |ISB zp |INX imp|SBC imm|NOP imp|SBC imm|CPX abs|SBC abs|INC abs|ISB abs",
            "BEQ rel|SBC izy|JAM imp|ISB izy|NOP zpx|SBC zpx|INC zpx|ISB zpx|SED imp|SBC aby|NOP imp|ISB aby|NOP abx|SBC abx|INC abx|ISB abx",
        ];

        var table = new (string, Mode)[256];
        for (int row = 0; row < 16; row++)
        {
            string[] cells = rows[row].Split('|');
            for (int col = 0; col < 16; col++)
            {
                string[] parts = cells[col].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var mode = parts[1] switch
                {
                    "imp" => Mode.Implied,
                    "acc" => Mode.Accumulator,
                    "imm" => Mode.Immediate,
                    "zp" => Mode.ZeroPage,
                    "zpx" => Mode.ZeroPageX,
                    "zpy" => Mode.ZeroPageY,
                    "abs" => Mode.Absolute,
                    "abx" => Mode.AbsoluteX,
                    "aby" => Mode.AbsoluteY,
                    "ind" => Mode.Indirect,
                    "izx" => Mode.IndirectX,
                    "izy" => Mode.IndirectY,
                    "rel" => Mode.Relative,
                    _ => throw new InvalidOperationException(parts[1]),
                };
                table[row * 16 + col] = (parts[0], mode);
            }
        }
        return table;
    }
}
