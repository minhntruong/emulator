using static Claude6502.AddressingMode;
using static Claude6502.Operation;

namespace Claude6502;

/// <summary>
/// The CMOS 65C02 as Western Design Center still makes it (W65C02S), with the bit
/// instructions (RMB, SMB, BBR, BBS), WAI and STP. It differs from the NMOS chips in that:
/// <list type="bullet">
/// <item>every undefined opcode is a NOP of some length;</item>
/// <item>correcting an indexed address reads the last instruction byte again, not a wrong address;</item>
/// <item>read-modify-write reads twice and writes once;</item>
/// <item>JMP ($xxFF) works, and takes a cycle more;</item>
/// <item>decimal ADC and SBC take a cycle more and set valid flags;</item>
/// <item>interrupts and reset clear D, and an NMI cannot swallow a BRK.</item>
/// </list>
/// </summary>
public sealed class Wdc65C02(IBus bus) : CpuBase(bus, Instructions)
{
    private static readonly Instruction[] Instructions = CreateInstructions();

    protected override bool DecimalTakesExtraCycle => true;
    protected override bool InterruptsClearDecimal => true;
    protected override bool NmiCanHijackBrk => false;
    protected override bool ReadyStopsWrites => true;
    protected override bool BranchPollsInThirdCycle => true;
    protected override bool ModifyWritesTwice => false;

    /// <summary>The last instruction byte, which is the one before PC at this point.</summary>
    protected override ushort FixupAddress(ushort unfixed) => (ushort)(PC - 1);

    /// <summary>The two constants come from the SingleStepTests; nothing else is known to confirm them.</summary>
    protected override ushort DecimalCycleAddress(ushort effectiveAddress) => Opcode switch
    {
        0x69 => 0x007F, // ADC #n
        0xE9 => 0x0000, // SBC #n
        _ => effectiveAddress,
    };

    /// <summary>Shifts and rotates save the cycle when no page is crossed. INC, DEC and stores do not.</summary>
    protected override bool NeedsFixupCycle(Instruction instruction, bool pageCrossed) =>
        pageCrossed || instruction.Access == MemoryAccess.Write || instruction.Operation is INC or DEC;

    protected override void StepSpecial(Operation operation, int step)
    {
        switch (operation)
        {
            case PHX: StepPush(X); break;
            case PHY: StepPush(Y); break;
            case PLX: if (StepPull()) X = SetNZ(DataBus); break;
            case PLY: if (StepPull()) Y = SetNZ(DataBus); break;
            case JMP when Opcode == 0x6C: StepJumpIndirect(step); break;
            case JMP: StepJumpIndexedIndirect(step); break;
            case BBR: StepBranchOnBit(step, branchIfSet: false); break;
            case BBS: StepBranchOnBit(step, branchIfSet: true); break;

            case WAI:
                if (step < 3) PrepareRead(PC);
                else WaitForInterrupt();
                break;

            case STP:
                if (step < 3) PrepareRead(PC);
                else Halt(PC);
                break;

            case NOP when Opcode is 0xDC or 0xFC: // 3 bytes, 4 cycles
                if (step < 3) PrepareFetch();
                else if (step == 3) PrepareRead((ushort)(PC - 1), last: true);
                else Finish();
                break;

            case NOP when Opcode == 0x5C: // 3 bytes, 8 cycles (the SingleStepTests say 4, other sources 8)
                if (step < 3) PrepareFetch();
                else if (step < 8) PrepareRead(PC, last: step == 7);
                else Finish();
                break;

            case NOP:
                // One byte, one cycle. Interrupts are not sampled, so they wait for a longer instruction.
                Finish();
                break;

            default: throw Unhandled(operation);
        }
    }

    /// <summary>JMP (abs). The fifth cycle still makes the NMOS chips' wrong access, the sixth corrects it.</summary>
    private void StepJumpIndirect(int step)
    {
        switch (step)
        {
            case 1: PrepareFetch(); break;
            case 2: Latch = DataBus; PrepareFetch(); break;
            case 3: _pointer = LatchedAddress; PrepareRead(_pointer); break;
            case 4: Latch = DataBus; PrepareRead((ushort)(_pointer & 0xFF00 | (byte)(_pointer + 1))); break;
            case 5: PrepareRead((ushort)(_pointer + 1), last: true); break;
            default: FinishAt(LatchedAddress); break;
        }
    }

    /// <summary>JMP (abs,X). The index is added while the first operand byte is read again.</summary>
    private void StepJumpIndexedIndirect(int step)
    {
        switch (step)
        {
            case 1: PrepareFetch(); break;
            case 2: Latch = DataBus; PrepareFetch(); break;
            case 3: _pointer = (ushort)(LatchedAddress + X); PrepareRead((ushort)(PC - 2)); break;
            case 4: PrepareRead(_pointer); break;
            case 5: Latch = DataBus; PrepareRead((ushort)(_pointer + 1), last: true); break;
            default: FinishAt(LatchedAddress); break;
        }
    }

    private ushort _pointer;
    /// <summary>BBRn and BBSn zp,offset. Bits 4-6 of the opcode are the bit number.</summary>
    private void StepBranchOnBit(int step, bool branchIfSet)
    {
        switch (step)
        {
            case 1: PrepareFetch(); break;
            case 2: PrepareRead(DataBus); break;
            case 3: Latch = DataBus; PrepareRead(AddressBus); break;
            case 4: PrepareFetch(last: true); break;
            default: BeginBranch((Latch & OpcodeBit) != 0 == branchIfSet, rereadsPC: true); break;
        }
    }

    private byte OpcodeBit => (byte)(1 << (Opcode >> 4 & 7));

    protected override void ExecuteRead(Operation operation, byte value)
    {
        if (operation == BIT && Opcode == 0x89) Z = (A & value) == 0; // BIT #n leaves N and V alone
        else base.ExecuteRead(operation, value);
    }

    protected override byte Modify(Operation operation, byte value)
    {
        switch (operation)
        {
            case TSB: Z = (A & value) == 0; return (byte)(value | A);
            case TRB: Z = (A & value) == 0; return (byte)(value & ~A);
            case SMB: return (byte)(value | OpcodeBit);
            case RMB: return (byte)(value & ~OpcodeBit);
            default: return base.Modify(operation, value);
        }
    }

    protected override byte ValueToStore(Operation operation, ref ushort address) =>
        operation == STZ ? (byte)0 : base.ValueToStore(operation, ref address);

    protected override void AddDecimal(byte value)
    {
        int low = (A & 0x0F) + (value & 0x0F) + (C ? 1 : 0);
        if (low > 0x09) low = ((low + 0x06) & 0x0F) + 0x10;
        int sum = (A & 0xF0) + (value & 0xF0) + low;
        V = (~(A ^ value) & (A ^ sum) & 0x80) != 0;
        if (sum >= 0xA0) sum += 0x60;
        C = sum >= 0x100;
        A = SetNZ((byte)sum);
    }

    protected override void SubtractDecimal(byte value)
    {
        int borrow = C ? 0 : 1;
        int low = (A & 0x0F) - (value & 0x0F) - borrow;
        int difference = A - value - borrow;
        if (difference < 0) difference -= 0x60;
        if (low < 0) difference -= 0x06;

        SubtractBinary(value); // for C and V
        A = SetNZ((byte)difference);
    }

    private static Instruction[] CreateInstructions()
    {
        var t = CreateDocumentedInstructions();

        // The undefined opcodes: one-byte NOPs, unless a longer one or a new instruction is set below.
        for (int row = 0; row < 0x100; row += 0x10)
        {
            t[row | 0x03] = t[row | 0x0B] = new(NOP, Special);
            t[row | 0x07] = new(row < 0x80 ? RMB : SMB, ZeroPage);
            t[row | 0x0F] = new(row < 0x80 ? BBR : BBS, Special);
        }
        foreach (int code in (int[])[0x02, 0x22, 0x42, 0x62, 0x82, 0xC2, 0xE2]) t[code] = new(NOP, Immediate);
        foreach (int code in (int[])[0x54, 0xD4, 0xF4]) t[code] = new(NOP, ZeroPageX);
        t[0x44] = new(NOP, ZeroPage);
        t[0x5C] = new(NOP, Special);
        t[0xDC] = t[0xFC] = new(NOP, Special);

        Operation[] accumulator = [ORA, AND, EOR, ADC, STA, LDA, CMP, SBC];
        for (int i = 0; i < 8; i++) t[i << 5 | 0x12] = new(accumulator[i], ZeroPageIndirect);

        t[0x04] = new(TSB, ZeroPage);
        t[0x0C] = new(TSB, Absolute);
        t[0x14] = new(TRB, ZeroPage);
        t[0x1C] = new(TRB, Absolute);
        t[0x64] = new(STZ, ZeroPage);
        t[0x74] = new(STZ, ZeroPageX);
        t[0x9C] = new(STZ, Absolute);
        t[0x9E] = new(STZ, AbsoluteX);
        t[0x34] = new(BIT, ZeroPageX);
        t[0x3C] = new(BIT, AbsoluteX);
        t[0x89] = new(BIT, Immediate);
        t[0x1A] = new(INC, Accumulator);
        t[0x3A] = new(DEC, Accumulator);
        t[0x5A] = new(PHY, Special);
        t[0x7A] = new(PLY, Special);
        t[0xDA] = new(PHX, Special);
        t[0xFA] = new(PLX, Special);
        t[0x7C] = new(JMP, Special);
        t[0x80] = new(BRA, Relative);
        t[0xCB] = new(WAI, Special);
        t[0xDB] = new(STP, Special);
        return t;
    }
}
