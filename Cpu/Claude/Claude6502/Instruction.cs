namespace Claude6502;

public enum Operation : byte
{
    // Documented on every 6502
    ADC, AND, ASL, BCC, BCS, BEQ, BIT, BMI, BNE, BPL, BRK, BVC, BVS, CLC, CLD, CLI, CLV, CMP, CPX, CPY,
    DEC, DEX, DEY, EOR, INC, INX, INY, JMP, JSR, LDA, LDX, LDY, LSR, NOP, ORA, PHA, PHP, PLA, PLP, ROL,
    ROR, RTI, RTS, SBC, SEC, SED, SEI, STA, STX, STY, TAX, TAY, TSX, TXA, TXS, TYA,

    // Undocumented, NMOS only
    ANC, ANE, ARR, ASR, DCP, ISB, JAM, LAS, LAX, LXA, RLA, RRA, SAX, SBX, SHA, SHS, SHX, SHY, SLO, SRE,

    // 65C02 only
    BBR, BBS, BRA, PHX, PHY, PLX, PLY, RMB, SMB, STP, STZ, TRB, TSB, WAI,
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
    IndirectX,        // (zp,X)
    IndirectY,        // (zp),Y
    ZeroPageIndirect, // (zp), 65C02 only
    Relative,

    /// <summary>The operation has its own cycle sequence: stack, jumps, BRK, WAI...</summary>
    Special,
}

/// <summary>What an instruction does at its effective address.</summary>
public enum MemoryAccess : byte { Read, Write, Modify }

/// <summary>One entry of a processor's 256-entry opcode table.</summary>
public readonly record struct Instruction(Operation Operation, AddressingMode Mode)
{
    public MemoryAccess Access { get; } = Operation switch
    {
        Operation.STA or Operation.STX or Operation.STY or Operation.STZ or Operation.SAX
            or Operation.SHA or Operation.SHS or Operation.SHX or Operation.SHY => MemoryAccess.Write,

        Operation.ASL or Operation.LSR or Operation.ROL or Operation.ROR or Operation.INC or Operation.DEC
            or Operation.SLO or Operation.RLA or Operation.SRE or Operation.RRA or Operation.DCP or Operation.ISB
            or Operation.TRB or Operation.TSB or Operation.RMB or Operation.SMB => MemoryAccess.Modify,

        _ => MemoryAccess.Read,
    };
}
