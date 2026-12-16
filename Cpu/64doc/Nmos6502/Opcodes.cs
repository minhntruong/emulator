namespace Nmos6502;

/// <summary>Mnemonics, using the names 64doc gives the undocumented instructions.</summary>
public enum Mnemonic : byte
{
    // Documented
    ADC, AND, ASL, BCC, BCS, BEQ, BIT, BMI, BNE, BPL, BRK, BVC, BVS, CLC, CLD, CLI,
    CLV, CMP, CPX, CPY, DEC, DEX, DEY, EOR, INC, INX, INY, JMP, JSR, LDA, LDX, LDY,
    LSR, NOP, ORA, PHA, PHP, PLA, PLP, ROL, ROR, RTI, RTS, SBC, SEC, SED, SEI, STA,
    STX, STY, TAX, TAY, TSX, TXA, TXS, TYA,

    // Undocumented: read-modify-write combinations
    SLO, // ASL + ORA
    RLA, // ROL + AND
    SRE, // LSR + EOR
    RRA, // ROR + ADC
    DCP, // DEC + CMP
    ISB, // INC + SBC

    // Undocumented: loads and stores
    SAX, // store A AND X
    LAX, // load A and X

    // Undocumented: immediate
    ANC, // AND, then C = N
    ASR, // AND, then LSR A (also called ALR)
    ARR, // AND, then ROR A with odd flags
    ANE, // A = (A | magic) & X & #imm (also called XAA)
    LXA, // A = X = (A | magic) & #imm
    SBX, // X = (A & X) - #imm, flags like CMP

    // Undocumented: "unusual" stores, AND with high byte of address + 1
    SHA, // A & X & (H+1)
    SHX, // X & (H+1)
    SHY, // Y & (H+1)
    SHS, // S = A & X, then S & (H+1) (also called TAS)
    LAS, // A = X = S = mem & S

    JAM, // halts the processor until reset (also called KIL)
}

public enum AddressingMode : byte
{
    Implied,
    Accumulator,
    Immediate,
    ZeroPage,
    ZeroPageX,
    ZeroPageY,
    Absolute,
    AbsoluteX,
    AbsoluteY,
    Indirect,  // JMP ($nnnn) only
    IndirectX, // ($nn,X)
    IndirectY, // ($nn),Y
    Relative,
}

public readonly record struct Opcode(byte Code, Mnemonic Mnemonic, AddressingMode Mode, bool Documented)
{
    public int Length => Mode switch
    {
        AddressingMode.Implied or AddressingMode.Accumulator => 1,
        AddressingMode.Absolute or AddressingMode.AbsoluteX or AddressingMode.AbsoluteY
            or AddressingMode.Indirect => 3,
        _ => 2,
    };
}

public static class Opcodes
{
    public static readonly Opcode[] Table = Build();

    private static Opcode[] Build()
    {
        // Rows are the high nybble, columns the low one. A '*' marks undocumented opcodes.
        string[] rows =
        [
            "BRK imp|ORA izx|JAM* imp|SLO* izx|NOP* zp |ORA zp |ASL zp |SLO* zp |PHP imp|ORA imm|ASL acc|ANC* imm|NOP* abs|ORA abs|ASL abs|SLO* abs",
            "BPL rel|ORA izy|JAM* imp|SLO* izy|NOP* zpx|ORA zpx|ASL zpx|SLO* zpx|CLC imp|ORA aby|NOP* imp|SLO* aby|NOP* abx|ORA abx|ASL abx|SLO* abx",
            "JSR abs|AND izx|JAM* imp|RLA* izx|BIT zp |AND zp |ROL zp |RLA* zp |PLP imp|AND imm|ROL acc|ANC* imm|BIT abs|AND abs|ROL abs|RLA* abs",
            "BMI rel|AND izy|JAM* imp|RLA* izy|NOP* zpx|AND zpx|ROL zpx|RLA* zpx|SEC imp|AND aby|NOP* imp|RLA* aby|NOP* abx|AND abx|ROL abx|RLA* abx",
            "RTI imp|EOR izx|JAM* imp|SRE* izx|NOP* zp |EOR zp |LSR zp |SRE* zp |PHA imp|EOR imm|LSR acc|ASR* imm|JMP abs|EOR abs|LSR abs|SRE* abs",
            "BVC rel|EOR izy|JAM* imp|SRE* izy|NOP* zpx|EOR zpx|LSR zpx|SRE* zpx|CLI imp|EOR aby|NOP* imp|SRE* aby|NOP* abx|EOR abx|LSR abx|SRE* abx",
            "RTS imp|ADC izx|JAM* imp|RRA* izx|NOP* zp |ADC zp |ROR zp |RRA* zp |PLA imp|ADC imm|ROR acc|ARR* imm|JMP ind|ADC abs|ROR abs|RRA* abs",
            "BVS rel|ADC izy|JAM* imp|RRA* izy|NOP* zpx|ADC zpx|ROR zpx|RRA* zpx|SEI imp|ADC aby|NOP* imp|RRA* aby|NOP* abx|ADC abx|ROR abx|RRA* abx",
            "NOP* imm|STA izx|NOP* imm|SAX* izx|STY zp |STA zp |STX zp |SAX* zp |DEY imp|NOP* imm|TXA imp|ANE* imm|STY abs|STA abs|STX abs|SAX* abs",
            "BCC rel|STA izy|JAM* imp|SHA* izy|STY zpx|STA zpx|STX zpy|SAX* zpy|TYA imp|STA aby|TXS imp|SHS* aby|SHY* abx|STA abx|SHX* aby|SHA* aby",
            "LDY imm|LDA izx|LDX imm|LAX* izx|LDY zp |LDA zp |LDX zp |LAX* zp |TAY imp|LDA imm|TAX imp|LXA* imm|LDY abs|LDA abs|LDX abs|LAX* abs",
            "BCS rel|LDA izy|JAM* imp|LAX* izy|LDY zpx|LDA zpx|LDX zpy|LAX* zpy|CLV imp|LDA aby|TSX imp|LAS* aby|LDY abx|LDA abx|LDX aby|LAX* aby",
            "CPY imm|CMP izx|NOP* imm|DCP* izx|CPY zp |CMP zp |DEC zp |DCP* zp |INY imp|CMP imm|DEX imp|SBX* imm|CPY abs|CMP abs|DEC abs|DCP* abs",
            "BNE rel|CMP izy|JAM* imp|DCP* izy|NOP* zpx|CMP zpx|DEC zpx|DCP* zpx|CLD imp|CMP aby|NOP* imp|DCP* aby|NOP* abx|CMP abx|DEC abx|DCP* abx",
            "CPX imm|SBC izx|NOP* imm|ISB* izx|CPX zp |SBC zp |INC zp |ISB* zp |INX imp|SBC imm|NOP imp|SBC* imm|CPX abs|SBC abs|INC abs|ISB* abs",
            "BEQ rel|SBC izy|JAM* imp|ISB* izy|NOP* zpx|SBC zpx|INC zpx|ISB* zpx|SED imp|SBC aby|NOP* imp|ISB* aby|NOP* abx|SBC abx|INC abx|ISB* abx",
        ];

        var table = new Opcode[256];
        for (int row = 0; row < 16; row++)
        {
            string[] cells = rows[row].Split('|');
            for (int col = 0; col < 16; col++)
            {
                string[] parts = cells[col].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                bool documented = !parts[0].EndsWith('*');
                var mnemonic = Enum.Parse<Mnemonic>(parts[0].TrimEnd('*'));
                var mode = parts[1] switch
                {
                    "imp" => AddressingMode.Implied,
                    "acc" => AddressingMode.Accumulator,
                    "imm" => AddressingMode.Immediate,
                    "zp" => AddressingMode.ZeroPage,
                    "zpx" => AddressingMode.ZeroPageX,
                    "zpy" => AddressingMode.ZeroPageY,
                    "abs" => AddressingMode.Absolute,
                    "abx" => AddressingMode.AbsoluteX,
                    "aby" => AddressingMode.AbsoluteY,
                    "ind" => AddressingMode.Indirect,
                    "izx" => AddressingMode.IndirectX,
                    "izy" => AddressingMode.IndirectY,
                    "rel" => AddressingMode.Relative,
                    _ => throw new InvalidOperationException(parts[1]),
                };
                int code = row * 16 + col;
                table[code] = new Opcode((byte)code, mnemonic, mode, documented);
            }
        }
        return table;
    }
}

public static class Disassembler
{
    /// <summary>Disassembles one instruction at <paramref name="address"/>. Reads memory with
    /// <paramref name="peek"/>, which should have no side effects.</summary>
    public static string Disassemble(Func<ushort, byte> peek, ushort address, out int length)
    {
        var op = Opcodes.Table[peek(address)];
        length = op.Length;
        byte lo = peek((ushort)(address + 1));
        byte hi = peek((ushort)(address + 2));
        ushort word = (ushort)(lo | hi << 8);
        string operand = op.Mode switch
        {
            AddressingMode.Implied => "",
            AddressingMode.Accumulator => " A",
            AddressingMode.Immediate => $" #${lo:X2}",
            AddressingMode.ZeroPage => $" ${lo:X2}",
            AddressingMode.ZeroPageX => $" ${lo:X2},X",
            AddressingMode.ZeroPageY => $" ${lo:X2},Y",
            AddressingMode.Absolute => $" ${word:X4}",
            AddressingMode.AbsoluteX => $" ${word:X4},X",
            AddressingMode.AbsoluteY => $" ${word:X4},Y",
            AddressingMode.Indirect => $" (${word:X4})",
            AddressingMode.IndirectX => $" (${lo:X2},X)",
            AddressingMode.IndirectY => $" (${lo:X2}),Y",
            AddressingMode.Relative => $" ${(ushort)(address + 2 + (sbyte)lo):X4}",
            _ => "",
        };
        return op.Mnemonic + operand;
    }
}
