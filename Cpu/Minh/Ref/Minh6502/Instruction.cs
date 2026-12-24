using static Minh6502.Mode;
using static Minh6502.Operation;

namespace Minh6502;

// The order matters: the CPU tells groups of operations apart by range.
public enum Operation : byte
{
    // Read a value
    LDA, LDX, LDY, AND, ORA, EOR,
    ADC, SBC, CMP, CPX, CPY, BIT,
    LAX, LAS, ANC, ASR, ARR, ANE, LXA, SBX, // undocumented

    // Write a register
    STA, STX, STY,
    SAX, SHA, SHX, SHY, SHS, // undocumented

    // Read, modify, write
    ASL, LSR, ROL, ROR, INC, DEC,
    SLO, RLA, SRE, RRA, DCP, ISB, // undocumented

    // Registers and flags only. The undocumented NOPs also come with an address, which they read.
    NOP, CLC, SEC, CLI, SEI, CLV, CLD, SED, TXS,
    TAX, TAY, TXA, TYA, TSX, INX, INY, DEX, DEY,

    // Flow and stack
    BPL, BMI, BVC, BVS, BCC, BCS, BNE, BEQ,
    JMP, JSR, RTS, RTI, BRK, PHA, PHP, PLA, PLP,
    JAM, // undocumented
}

public enum Mode : byte
{
    Imp, // implied, and accumulator for the shifts
    Imm, // #$nn
    Zpg, // $nn
    ZpX, // $nn,X
    ZpY, // $nn,Y
    Abs, // $nnnn
    AbX, // $nnnn,X
    AbY, // $nnnn,Y
    Ind, // ($nnnn)
    InX, // ($nn,X)
    InY, // ($nn),Y
    Rel, // branches
}

public readonly struct Instruction(Operation operation, Mode mode)
{
    public Operation Operation { get; } = operation;

    public Mode Mode { get; } = mode;

    // The state that follows Fetch.
    public State FirstState { get; } = FirstStateOf(operation, mode);

    // The state that accesses the operand once its address is known.
    public State OperandState { get; } = operation switch
    {
        >= STA and <= SHS => State.WriteOperand,
        >= ASL and <= ISB => State.ModifyRead,
        _ => State.ReadOperand,
    };

    private static State FirstStateOf(Operation operation, Mode mode) => operation switch
    {
        BRK => State.BrkPadding,
        JSR => State.JsrLow,
        RTS => State.RtsOperand,
        RTI => State.RtiOperand,
        PHA or PHP => State.PushOperand,
        PLA or PLP => State.PullOperand,
        JAM => State.JamOperand,
        JMP => mode == Ind ? State.JumpPointerLow : State.JumpLow,
        _ => mode switch
        {
            Imp => State.Implied,
            Imm => State.Immediate,
            Zpg or ZpX or ZpY => State.ZeroPageAddress,
            Abs or AbX or AbY => State.AbsoluteLow,
            InX or InY => State.PointerAddress,
            _ => State.BranchOffset,
        },
    };

    // All 256 opcodes of the NMOS 6502.
    public static readonly Instruction[] Table =
    [
        /* 00 */ new(BRK, Imp), new(ORA, InX), new(JAM, Imp), new(SLO, InX), new(NOP, Zpg), new(ORA, Zpg), new(ASL, Zpg), new(SLO, Zpg),
        /* 08 */ new(PHP, Imp), new(ORA, Imm), new(ASL, Imp), new(ANC, Imm), new(NOP, Abs), new(ORA, Abs), new(ASL, Abs), new(SLO, Abs),
        /* 10 */ new(BPL, Rel), new(ORA, InY), new(JAM, Imp), new(SLO, InY), new(NOP, ZpX), new(ORA, ZpX), new(ASL, ZpX), new(SLO, ZpX),
        /* 18 */ new(CLC, Imp), new(ORA, AbY), new(NOP, Imp), new(SLO, AbY), new(NOP, AbX), new(ORA, AbX), new(ASL, AbX), new(SLO, AbX),
        /* 20 */ new(JSR, Abs), new(AND, InX), new(JAM, Imp), new(RLA, InX), new(BIT, Zpg), new(AND, Zpg), new(ROL, Zpg), new(RLA, Zpg),
        /* 28 */ new(PLP, Imp), new(AND, Imm), new(ROL, Imp), new(ANC, Imm), new(BIT, Abs), new(AND, Abs), new(ROL, Abs), new(RLA, Abs),
        /* 30 */ new(BMI, Rel), new(AND, InY), new(JAM, Imp), new(RLA, InY), new(NOP, ZpX), new(AND, ZpX), new(ROL, ZpX), new(RLA, ZpX),
        /* 38 */ new(SEC, Imp), new(AND, AbY), new(NOP, Imp), new(RLA, AbY), new(NOP, AbX), new(AND, AbX), new(ROL, AbX), new(RLA, AbX),
        /* 40 */ new(RTI, Imp), new(EOR, InX), new(JAM, Imp), new(SRE, InX), new(NOP, Zpg), new(EOR, Zpg), new(LSR, Zpg), new(SRE, Zpg),
        /* 48 */ new(PHA, Imp), new(EOR, Imm), new(LSR, Imp), new(ASR, Imm), new(JMP, Abs), new(EOR, Abs), new(LSR, Abs), new(SRE, Abs),
        /* 50 */ new(BVC, Rel), new(EOR, InY), new(JAM, Imp), new(SRE, InY), new(NOP, ZpX), new(EOR, ZpX), new(LSR, ZpX), new(SRE, ZpX),
        /* 58 */ new(CLI, Imp), new(EOR, AbY), new(NOP, Imp), new(SRE, AbY), new(NOP, AbX), new(EOR, AbX), new(LSR, AbX), new(SRE, AbX),
        /* 60 */ new(RTS, Imp), new(ADC, InX), new(JAM, Imp), new(RRA, InX), new(NOP, Zpg), new(ADC, Zpg), new(ROR, Zpg), new(RRA, Zpg),
        /* 68 */ new(PLA, Imp), new(ADC, Imm), new(ROR, Imp), new(ARR, Imm), new(JMP, Ind), new(ADC, Abs), new(ROR, Abs), new(RRA, Abs),
        /* 70 */ new(BVS, Rel), new(ADC, InY), new(JAM, Imp), new(RRA, InY), new(NOP, ZpX), new(ADC, ZpX), new(ROR, ZpX), new(RRA, ZpX),
        /* 78 */ new(SEI, Imp), new(ADC, AbY), new(NOP, Imp), new(RRA, AbY), new(NOP, AbX), new(ADC, AbX), new(ROR, AbX), new(RRA, AbX),
        /* 80 */ new(NOP, Imm), new(STA, InX), new(NOP, Imm), new(SAX, InX), new(STY, Zpg), new(STA, Zpg), new(STX, Zpg), new(SAX, Zpg),
        /* 88 */ new(DEY, Imp), new(NOP, Imm), new(TXA, Imp), new(ANE, Imm), new(STY, Abs), new(STA, Abs), new(STX, Abs), new(SAX, Abs),
        /* 90 */ new(BCC, Rel), new(STA, InY), new(JAM, Imp), new(SHA, InY), new(STY, ZpX), new(STA, ZpX), new(STX, ZpY), new(SAX, ZpY),
        /* 98 */ new(TYA, Imp), new(STA, AbY), new(TXS, Imp), new(SHS, AbY), new(SHY, AbX), new(STA, AbX), new(SHX, AbY), new(SHA, AbY),
        /* A0 */ new(LDY, Imm), new(LDA, InX), new(LDX, Imm), new(LAX, InX), new(LDY, Zpg), new(LDA, Zpg), new(LDX, Zpg), new(LAX, Zpg),
        /* A8 */ new(TAY, Imp), new(LDA, Imm), new(TAX, Imp), new(LXA, Imm), new(LDY, Abs), new(LDA, Abs), new(LDX, Abs), new(LAX, Abs),
        /* B0 */ new(BCS, Rel), new(LDA, InY), new(JAM, Imp), new(LAX, InY), new(LDY, ZpX), new(LDA, ZpX), new(LDX, ZpY), new(LAX, ZpY),
        /* B8 */ new(CLV, Imp), new(LDA, AbY), new(TSX, Imp), new(LAS, AbY), new(LDY, AbX), new(LDA, AbX), new(LDX, AbY), new(LAX, AbY),
        /* C0 */ new(CPY, Imm), new(CMP, InX), new(NOP, Imm), new(DCP, InX), new(CPY, Zpg), new(CMP, Zpg), new(DEC, Zpg), new(DCP, Zpg),
        /* C8 */ new(INY, Imp), new(CMP, Imm), new(DEX, Imp), new(SBX, Imm), new(CPY, Abs), new(CMP, Abs), new(DEC, Abs), new(DCP, Abs),
        /* D0 */ new(BNE, Rel), new(CMP, InY), new(JAM, Imp), new(DCP, InY), new(NOP, ZpX), new(CMP, ZpX), new(DEC, ZpX), new(DCP, ZpX),
        /* D8 */ new(CLD, Imp), new(CMP, AbY), new(NOP, Imp), new(DCP, AbY), new(NOP, AbX), new(CMP, AbX), new(DEC, AbX), new(DCP, AbX),
        /* E0 */ new(CPX, Imm), new(SBC, InX), new(NOP, Imm), new(ISB, InX), new(CPX, Zpg), new(SBC, Zpg), new(INC, Zpg), new(ISB, Zpg),
        /* E8 */ new(INX, Imp), new(SBC, Imm), new(NOP, Imp), new(SBC, Imm), new(CPX, Abs), new(SBC, Abs), new(INC, Abs), new(ISB, Abs),
        /* F0 */ new(BEQ, Rel), new(SBC, InY), new(JAM, Imp), new(ISB, InY), new(NOP, ZpX), new(SBC, ZpX), new(INC, ZpX), new(ISB, ZpX),
        /* F8 */ new(SED, Imp), new(SBC, AbY), new(NOP, Imp), new(ISB, AbY), new(NOP, AbX), new(SBC, AbX), new(INC, AbX), new(ISB, AbX),
    ];
}
