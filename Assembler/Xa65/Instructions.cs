namespace Xa65;

/// <summary>
/// Fluent extension methods that let callers build a 6502 program against an
/// <see cref="Assembler"/> instruction by instruction, instead of writing the
/// source as text (similar in spirit to the small in-code assembler used by
/// the BenEater machine project, but covering the full documented NMOS 6502
/// instruction set and reusing <see cref="Assembler"/>'s own two-pass
/// resolution of labels and addressing modes).
/// </summary>
/// <example>
/// <code>
/// var a = new Assembler();
/// a.Label("reset").LdxImm(0xFF).Txs();
/// a.LdaImm(0x01).Sta(0x6000);
/// ObjectModule module = a.Build();
/// </code>
/// </example>
public static class Instructions
{
    private static string Hex(int value) => $"${value:X}";

    // ---- Implied (no operand) -------------------------------------------------

    public static Assembler Brk(this Assembler a) => a.Emit("BRK");
    public static Assembler Clc(this Assembler a) => a.Emit("CLC");
    public static Assembler Cld(this Assembler a) => a.Emit("CLD");
    public static Assembler Cli(this Assembler a) => a.Emit("CLI");
    public static Assembler Clv(this Assembler a) => a.Emit("CLV");
    public static Assembler Dex(this Assembler a) => a.Emit("DEX");
    public static Assembler Dey(this Assembler a) => a.Emit("DEY");
    public static Assembler Inx(this Assembler a) => a.Emit("INX");
    public static Assembler Iny(this Assembler a) => a.Emit("INY");
    public static Assembler Nop(this Assembler a) => a.Emit("NOP");
    public static Assembler Pha(this Assembler a) => a.Emit("PHA");
    public static Assembler Php(this Assembler a) => a.Emit("PHP");
    public static Assembler Pla(this Assembler a) => a.Emit("PLA");
    public static Assembler Plp(this Assembler a) => a.Emit("PLP");
    public static Assembler Rti(this Assembler a) => a.Emit("RTI");
    public static Assembler Rts(this Assembler a) => a.Emit("RTS");
    public static Assembler Sec(this Assembler a) => a.Emit("SEC");
    public static Assembler Sed(this Assembler a) => a.Emit("SED");
    public static Assembler Sei(this Assembler a) => a.Emit("SEI");
    public static Assembler Tax(this Assembler a) => a.Emit("TAX");
    public static Assembler Tay(this Assembler a) => a.Emit("TAY");
    public static Assembler Tsx(this Assembler a) => a.Emit("TSX");
    public static Assembler Txa(this Assembler a) => a.Emit("TXA");
    public static Assembler Txs(this Assembler a) => a.Emit("TXS");
    public static Assembler Tya(this Assembler a) => a.Emit("TYA");

    // ---- Relative branches ------------------------------------------------

    public static Assembler Bcc(this Assembler a, string label) => a.Emit($"BCC {label}");
    public static Assembler Bcs(this Assembler a, string label) => a.Emit($"BCS {label}");
    public static Assembler Beq(this Assembler a, string label) => a.Emit($"BEQ {label}");
    public static Assembler Bmi(this Assembler a, string label) => a.Emit($"BMI {label}");
    public static Assembler Bne(this Assembler a, string label) => a.Emit($"BNE {label}");
    public static Assembler Bpl(this Assembler a, string label) => a.Emit($"BPL {label}");
    public static Assembler Bvc(this Assembler a, string label) => a.Emit($"BVC {label}");
    public static Assembler Bvs(this Assembler a, string label) => a.Emit($"BVS {label}");

    // ---- JMP / JSR ----------------------------------------------------------

    public static Assembler Jmp(this Assembler a, int address) => a.Emit($"JMP {Hex(address)}");
    public static Assembler Jmp(this Assembler a, string label) => a.Emit($"JMP {label}");
    public static Assembler JmpInd(this Assembler a, int address) => a.Emit($"JMP ({Hex(address)})");
    public static Assembler JmpInd(this Assembler a, string label) => a.Emit($"JMP ({label})");
    public static Assembler Jsr(this Assembler a, int address) => a.Emit($"JSR {Hex(address)}");
    public static Assembler Jsr(this Assembler a, string label) => a.Emit($"JSR {label}");

    // ---- BIT (zero page / absolute only) -------------------------------------

    public static Assembler Bit(this Assembler a, int address) => a.Emit($"BIT {Hex(address)}");
    public static Assembler Bit(this Assembler a, string label) => a.Emit($"BIT {label}");

    // ---- CPX / CPY (immediate, zero page / absolute) -------------------------

    public static Assembler CpxImm(this Assembler a, byte value) => a.Emit($"CPX #{value}");
    public static Assembler Cpx(this Assembler a, int address) => a.Emit($"CPX {Hex(address)}");
    public static Assembler Cpx(this Assembler a, string label) => a.Emit($"CPX {label}");

    public static Assembler CpyImm(this Assembler a, byte value) => a.Emit($"CPY #{value}");
    public static Assembler Cpy(this Assembler a, int address) => a.Emit($"CPY {Hex(address)}");
    public static Assembler Cpy(this Assembler a, string label) => a.Emit($"CPY {label}");

    // ---- DEC / INC (zero page / absolute, plain and X-indexed) ---------------

    public static Assembler Dec(this Assembler a, int address) => a.Emit($"DEC {Hex(address)}");
    public static Assembler Dec(this Assembler a, string label) => a.Emit($"DEC {label}");
    public static Assembler DecX(this Assembler a, int address) => a.Emit($"DEC {Hex(address)},X");
    public static Assembler DecX(this Assembler a, string label) => a.Emit($"DEC {label},X");

    public static Assembler Inc(this Assembler a, int address) => a.Emit($"INC {Hex(address)}");
    public static Assembler Inc(this Assembler a, string label) => a.Emit($"INC {label}");
    public static Assembler IncX(this Assembler a, int address) => a.Emit($"INC {Hex(address)},X");
    public static Assembler IncX(this Assembler a, string label) => a.Emit($"INC {label},X");

    // ---- STX / STY (zero page / absolute, plus Y/X-indexed zero page) --------

    public static Assembler Stx(this Assembler a, int address) => a.Emit($"STX {Hex(address)}");
    public static Assembler Stx(this Assembler a, string label) => a.Emit($"STX {label}");
    public static Assembler StxY(this Assembler a, int address) => a.Emit($"STX {Hex(address)},Y");
    public static Assembler StxY(this Assembler a, string label) => a.Emit($"STX {label},Y");

    public static Assembler Sty(this Assembler a, int address) => a.Emit($"STY {Hex(address)}");
    public static Assembler Sty(this Assembler a, string label) => a.Emit($"STY {label}");
    public static Assembler StyX(this Assembler a, int address) => a.Emit($"STY {Hex(address)},X");
    public static Assembler StyX(this Assembler a, string label) => a.Emit($"STY {label},X");

    // ---- LDX / LDY (immediate, zero page / absolute, plain and indexed) ------

    public static Assembler LdxImm(this Assembler a, byte value) => a.Emit($"LDX #{value}");
    public static Assembler Ldx(this Assembler a, int address) => a.Emit($"LDX {Hex(address)}");
    public static Assembler Ldx(this Assembler a, string label) => a.Emit($"LDX {label}");
    public static Assembler LdxY(this Assembler a, int address) => a.Emit($"LDX {Hex(address)},Y");
    public static Assembler LdxY(this Assembler a, string label) => a.Emit($"LDX {label},Y");

    public static Assembler LdyImm(this Assembler a, byte value) => a.Emit($"LDY #{value}");
    public static Assembler Ldy(this Assembler a, int address) => a.Emit($"LDY {Hex(address)}");
    public static Assembler Ldy(this Assembler a, string label) => a.Emit($"LDY {label}");
    public static Assembler LdyX(this Assembler a, int address) => a.Emit($"LDY {Hex(address)},X");
    public static Assembler LdyX(this Assembler a, string label) => a.Emit($"LDY {label},X");

    // ---- ASL / LSR / ROL / ROR (accumulator, zero page / absolute, X-indexed) -

    public static Assembler AslA(this Assembler a) => a.Emit("ASL A");
    public static Assembler Asl(this Assembler a, int address) => a.Emit($"ASL {Hex(address)}");
    public static Assembler Asl(this Assembler a, string label) => a.Emit($"ASL {label}");
    public static Assembler AslX(this Assembler a, int address) => a.Emit($"ASL {Hex(address)},X");
    public static Assembler AslX(this Assembler a, string label) => a.Emit($"ASL {label},X");

    public static Assembler LsrA(this Assembler a) => a.Emit("LSR A");
    public static Assembler Lsr(this Assembler a, int address) => a.Emit($"LSR {Hex(address)}");
    public static Assembler Lsr(this Assembler a, string label) => a.Emit($"LSR {label}");
    public static Assembler LsrX(this Assembler a, int address) => a.Emit($"LSR {Hex(address)},X");
    public static Assembler LsrX(this Assembler a, string label) => a.Emit($"LSR {label},X");

    public static Assembler RolA(this Assembler a) => a.Emit("ROL A");
    public static Assembler Rol(this Assembler a, int address) => a.Emit($"ROL {Hex(address)}");
    public static Assembler Rol(this Assembler a, string label) => a.Emit($"ROL {label}");
    public static Assembler RolX(this Assembler a, int address) => a.Emit($"ROL {Hex(address)},X");
    public static Assembler RolX(this Assembler a, string label) => a.Emit($"ROL {label},X");

    public static Assembler RorA(this Assembler a) => a.Emit("ROR A");
    public static Assembler Ror(this Assembler a, int address) => a.Emit($"ROR {Hex(address)}");
    public static Assembler Ror(this Assembler a, string label) => a.Emit($"ROR {label}");
    public static Assembler RorX(this Assembler a, int address) => a.Emit($"ROR {Hex(address)},X");
    public static Assembler RorX(this Assembler a, string label) => a.Emit($"ROR {label},X");

    // ---- STA (no immediate, but every other addressing mode) ------------------

    public static Assembler Sta(this Assembler a, int address) => a.Emit($"STA {Hex(address)}");
    public static Assembler Sta(this Assembler a, string label) => a.Emit($"STA {label}");
    public static Assembler StaX(this Assembler a, int address) => a.Emit($"STA {Hex(address)},X");
    public static Assembler StaX(this Assembler a, string label) => a.Emit($"STA {label},X");
    public static Assembler StaY(this Assembler a, int address) => a.Emit($"STA {Hex(address)},Y");
    public static Assembler StaY(this Assembler a, string label) => a.Emit($"STA {label},Y");
    public static Assembler StaIndX(this Assembler a, int address) => a.Emit($"STA ({Hex(address)},X)");
    public static Assembler StaIndX(this Assembler a, string label) => a.Emit($"STA ({label},X)");
    public static Assembler StaIndY(this Assembler a, int address) => a.Emit($"STA ({Hex(address)}),Y");
    public static Assembler StaIndY(this Assembler a, string label) => a.Emit($"STA ({label}),Y");

    // ---- ADC, AND, CMP, EOR, LDA, ORA, SBC: full 8-mode arithmetic/logic group -

    public static Assembler AdcImm(this Assembler a, byte value) => a.Emit($"ADC #{value}");
    public static Assembler Adc(this Assembler a, int address) => a.Emit($"ADC {Hex(address)}");
    public static Assembler Adc(this Assembler a, string label) => a.Emit($"ADC {label}");
    public static Assembler AdcX(this Assembler a, int address) => a.Emit($"ADC {Hex(address)},X");
    public static Assembler AdcX(this Assembler a, string label) => a.Emit($"ADC {label},X");
    public static Assembler AdcY(this Assembler a, int address) => a.Emit($"ADC {Hex(address)},Y");
    public static Assembler AdcY(this Assembler a, string label) => a.Emit($"ADC {label},Y");
    public static Assembler AdcIndX(this Assembler a, int address) => a.Emit($"ADC ({Hex(address)},X)");
    public static Assembler AdcIndX(this Assembler a, string label) => a.Emit($"ADC ({label},X)");
    public static Assembler AdcIndY(this Assembler a, int address) => a.Emit($"ADC ({Hex(address)}),Y");
    public static Assembler AdcIndY(this Assembler a, string label) => a.Emit($"ADC ({label}),Y");

    public static Assembler AndImm(this Assembler a, byte value) => a.Emit($"AND #{value}");
    public static Assembler And(this Assembler a, int address) => a.Emit($"AND {Hex(address)}");
    public static Assembler And(this Assembler a, string label) => a.Emit($"AND {label}");
    public static Assembler AndX(this Assembler a, int address) => a.Emit($"AND {Hex(address)},X");
    public static Assembler AndX(this Assembler a, string label) => a.Emit($"AND {label},X");
    public static Assembler AndY(this Assembler a, int address) => a.Emit($"AND {Hex(address)},Y");
    public static Assembler AndY(this Assembler a, string label) => a.Emit($"AND {label},Y");
    public static Assembler AndIndX(this Assembler a, int address) => a.Emit($"AND ({Hex(address)},X)");
    public static Assembler AndIndX(this Assembler a, string label) => a.Emit($"AND ({label},X)");
    public static Assembler AndIndY(this Assembler a, int address) => a.Emit($"AND ({Hex(address)}),Y");
    public static Assembler AndIndY(this Assembler a, string label) => a.Emit($"AND ({label}),Y");

    public static Assembler CmpImm(this Assembler a, byte value) => a.Emit($"CMP #{value}");
    public static Assembler Cmp(this Assembler a, int address) => a.Emit($"CMP {Hex(address)}");
    public static Assembler Cmp(this Assembler a, string label) => a.Emit($"CMP {label}");
    public static Assembler CmpX(this Assembler a, int address) => a.Emit($"CMP {Hex(address)},X");
    public static Assembler CmpX(this Assembler a, string label) => a.Emit($"CMP {label},X");
    public static Assembler CmpY(this Assembler a, int address) => a.Emit($"CMP {Hex(address)},Y");
    public static Assembler CmpY(this Assembler a, string label) => a.Emit($"CMP {label},Y");
    public static Assembler CmpIndX(this Assembler a, int address) => a.Emit($"CMP ({Hex(address)},X)");
    public static Assembler CmpIndX(this Assembler a, string label) => a.Emit($"CMP ({label},X)");
    public static Assembler CmpIndY(this Assembler a, int address) => a.Emit($"CMP ({Hex(address)}),Y");
    public static Assembler CmpIndY(this Assembler a, string label) => a.Emit($"CMP ({label}),Y");

    public static Assembler EorImm(this Assembler a, byte value) => a.Emit($"EOR #{value}");
    public static Assembler Eor(this Assembler a, int address) => a.Emit($"EOR {Hex(address)}");
    public static Assembler Eor(this Assembler a, string label) => a.Emit($"EOR {label}");
    public static Assembler EorX(this Assembler a, int address) => a.Emit($"EOR {Hex(address)},X");
    public static Assembler EorX(this Assembler a, string label) => a.Emit($"EOR {label},X");
    public static Assembler EorY(this Assembler a, int address) => a.Emit($"EOR {Hex(address)},Y");
    public static Assembler EorY(this Assembler a, string label) => a.Emit($"EOR {label},Y");
    public static Assembler EorIndX(this Assembler a, int address) => a.Emit($"EOR ({Hex(address)},X)");
    public static Assembler EorIndX(this Assembler a, string label) => a.Emit($"EOR ({label},X)");
    public static Assembler EorIndY(this Assembler a, int address) => a.Emit($"EOR ({Hex(address)}),Y");
    public static Assembler EorIndY(this Assembler a, string label) => a.Emit($"EOR ({label}),Y");

    public static Assembler LdaImm(this Assembler a, byte value) => a.Emit($"LDA #{value}");
    public static Assembler Lda(this Assembler a, int address) => a.Emit($"LDA {Hex(address)}");
    public static Assembler Lda(this Assembler a, string label) => a.Emit($"LDA {label}");
    public static Assembler LdaX(this Assembler a, int address) => a.Emit($"LDA {Hex(address)},X");
    public static Assembler LdaX(this Assembler a, string label) => a.Emit($"LDA {label},X");
    public static Assembler LdaY(this Assembler a, int address) => a.Emit($"LDA {Hex(address)},Y");
    public static Assembler LdaY(this Assembler a, string label) => a.Emit($"LDA {label},Y");
    public static Assembler LdaIndX(this Assembler a, int address) => a.Emit($"LDA ({Hex(address)},X)");
    public static Assembler LdaIndX(this Assembler a, string label) => a.Emit($"LDA ({label},X)");
    public static Assembler LdaIndY(this Assembler a, int address) => a.Emit($"LDA ({Hex(address)}),Y");
    public static Assembler LdaIndY(this Assembler a, string label) => a.Emit($"LDA ({label}),Y");

    public static Assembler OraImm(this Assembler a, byte value) => a.Emit($"ORA #{value}");
    public static Assembler Ora(this Assembler a, int address) => a.Emit($"ORA {Hex(address)}");
    public static Assembler Ora(this Assembler a, string label) => a.Emit($"ORA {label}");
    public static Assembler OraX(this Assembler a, int address) => a.Emit($"ORA {Hex(address)},X");
    public static Assembler OraX(this Assembler a, string label) => a.Emit($"ORA {label},X");
    public static Assembler OraY(this Assembler a, int address) => a.Emit($"ORA {Hex(address)},Y");
    public static Assembler OraY(this Assembler a, string label) => a.Emit($"ORA {label},Y");
    public static Assembler OraIndX(this Assembler a, int address) => a.Emit($"ORA ({Hex(address)},X)");
    public static Assembler OraIndX(this Assembler a, string label) => a.Emit($"ORA ({label},X)");
    public static Assembler OraIndY(this Assembler a, int address) => a.Emit($"ORA ({Hex(address)}),Y");
    public static Assembler OraIndY(this Assembler a, string label) => a.Emit($"ORA ({label}),Y");

    public static Assembler SbcImm(this Assembler a, byte value) => a.Emit($"SBC #{value}");
    public static Assembler Sbc(this Assembler a, int address) => a.Emit($"SBC {Hex(address)}");
    public static Assembler Sbc(this Assembler a, string label) => a.Emit($"SBC {label}");
    public static Assembler SbcX(this Assembler a, int address) => a.Emit($"SBC {Hex(address)},X");
    public static Assembler SbcX(this Assembler a, string label) => a.Emit($"SBC {label},X");
    public static Assembler SbcY(this Assembler a, int address) => a.Emit($"SBC {Hex(address)},Y");
    public static Assembler SbcY(this Assembler a, string label) => a.Emit($"SBC {label},Y");
    public static Assembler SbcIndX(this Assembler a, int address) => a.Emit($"SBC ({Hex(address)},X)");
    public static Assembler SbcIndX(this Assembler a, string label) => a.Emit($"SBC ({label},X)");
    public static Assembler SbcIndY(this Assembler a, int address) => a.Emit($"SBC ({Hex(address)}),Y");
    public static Assembler SbcIndY(this Assembler a, string label) => a.Emit($"SBC ({label}),Y");
}
