using static Claude6502.AddressingMode;
using static Claude6502.Operation;

namespace Claude6502;

/// <summary>
/// What the NMOS chips share beyond <see cref="CpuBase"/>: the undocumented opcodes, the
/// JMP ($xxFF) bug, and decimal arithmetic that leaves odd N, V and Z flags.
/// </summary>
public abstract class NmosCpu : CpuBase
{
    private static readonly Instruction[] Instructions = CreateInstructions();

    private protected NmosCpu(IBus bus) : base(bus, Instructions) { }

    /// <summary>The bits ANE ($8B) ORs into A. It varies between chips and with temperature.</summary>
    public byte AneMagic { get; set; } = 0xEE;

    /// <summary>The bits LXA ($AB) ORs into A. It varies between chips.</summary>
    public byte LxaMagic { get; set; } = 0xEE;

    protected override void StepSpecial(Operation operation, int step)
    {
        switch (operation)
        {
            case JMP: // indirect
                switch (step)
                {
                    case 1: PrepareFetch(); break;
                    case 2: Latch = DataBus; PrepareFetch(); break;
                    case 3: PrepareRead(LatchedAddress); break;
                    case 4:
                        // The bug: the pointer's low byte is incremented without a carry into the high byte.
                        Latch = DataBus;
                        PrepareRead((ushort)(AddressBus & 0xFF00 | (byte)(AddressBus + 1)), last: true);
                        break;
                    default: FinishAt(LatchedAddress); break;
                }
                break;

            case JAM:
                if (step == 1) PrepareRead(PC);
                else Halt(0xFFFF);
                break;

            default: throw Unhandled(operation);
        }
    }

    protected override void ExecuteRead(Operation operation, byte value)
    {
        switch (operation)
        {
            case LAX: A = X = SetNZ(value); break;
            case LAS: A = X = S = SetNZ((byte)(value & S)); break;
            case ANC:
                A = SetNZ((byte)(A & value));
                C = N;
                break;
            case ASR: A = SetNZ(ShiftRight((byte)(A & value), carryIn: false)); break;
            case ARR: AndThenRotateRight(value); break;
            case ANE: A = SetNZ((byte)((A | AneMagic) & X & value)); break;
            case LXA: A = X = SetNZ((byte)((A | LxaMagic) & value)); break;
            case SBX:
                byte masked = (byte)(A & X);
                Compare(masked, value);
                X = (byte)(masked - value);
                break;
            default: base.ExecuteRead(operation, value); break;
        }
    }

    protected override byte Modify(Operation operation, byte value)
    {
        switch (operation)
        {
            case SLO: value = ShiftLeft(value, carryIn: false); A = SetNZ((byte)(A | value)); return value;
            case RLA: value = ShiftLeft(value, carryIn: C); A = SetNZ((byte)(A & value)); return value;
            case SRE: value = ShiftRight(value, carryIn: false); A = SetNZ((byte)(A ^ value)); return value;
            case RRA: value = ShiftRight(value, carryIn: C); Add(value); return value;
            case DCP: value--; Compare(A, value); return value;
            case ISB: value++; Subtract(value); return value;
            default: return base.Modify(operation, value);
        }
    }

    protected override byte ValueToStore(Operation operation, ref ushort address)
    {
        switch (operation)
        {
            case SAX: return (byte)(A & X);
            case SHA: return AndHighByte((byte)(A & X), ref address);
            case SHX: return AndHighByte(X, ref address);
            case SHY: return AndHighByte(Y, ref address);
            case SHS: S = (byte)(A & X); return AndHighByte(S, ref address);
            default: return base.ValueToStore(operation, ref address);
        }
    }

    /// <summary>
    /// The unstable stores write their value ANDed with the base address's high byte plus one.
    /// If indexing crossed a page, that result also replaces the high byte of the address.
    /// </summary>
    private byte AndHighByte(byte value, ref ushort address)
    {
        value &= (byte)(BaseHigh + 1);
        if (address >> 8 != BaseHigh) address = (ushort)(value << 8 | address & 0x00FF);
        return value;
    }

    protected override void AddDecimal(byte value)
    {
        int carry = C ? 1 : 0;
        int low = (A & 0x0F) + (value & 0x0F) + carry;
        if (low > 0x09) low = ((low + 0x06) & 0x0F) + 0x10;
        int sum = (A & 0xF0) + (value & 0xF0) + low;

        // Z is that of the binary sum; N and V are taken before the high digit is corrected.
        Z = (byte)(A + value + carry) == 0;
        N = (sum & 0x80) != 0;
        V = (~(A ^ value) & (A ^ sum) & 0x80) != 0;

        if (sum >= 0xA0) sum += 0x60;
        C = sum >= 0x100;
        A = (byte)sum;
    }

    protected override void SubtractDecimal(byte value)
    {
        int low = (A & 0x0F) - (value & 0x0F) - (C ? 0 : 1);
        if (low < 0) low = ((low - 0x06) & 0x0F) - 0x10;
        int difference = (A & 0xF0) - (value & 0xF0) + low;
        if (difference < 0) difference -= 0x60;

        SubtractBinary(value); // all flags are those of the binary subtraction
        A = (byte)difference;
    }

    /// <summary>ARR: AND and ROR with a piece of the adder mixed in, which shows in C and V.</summary>
    private void AndThenRotateRight(byte value)
    {
        byte masked = (byte)(A & value);
        byte rotated = SetNZ((byte)(masked >> 1 | (C ? 0x80 : 0)));
        V = ((masked ^ rotated) & 0x40) != 0;

        if (D && HasDecimalMode)
        {
            int low = masked & 0x0F, high = masked >> 4;
            if (low + (low & 1) > 5) rotated = (byte)(rotated & 0xF0 | (rotated + 0x06) & 0x0F);
            C = high + (high & 1) > 5;
            if (C) rotated += 0x60;
        }
        else
        {
            C = (rotated & 0x40) != 0;
        }
        A = rotated;
    }

    private static Instruction[] CreateInstructions()
    {
        var t = CreateDocumentedInstructions();

        // Most undocumented opcodes do what their two neighbours do, at the same time.
        Operation[] combined = [SLO, RLA, SRE, RRA, SAX, LAX, DCP, ISB];
        for (int i = 0; i < 8; i++)
        {
            int row = i << 5;
            bool usesX = combined[i] is SAX or LAX; // so the index must be Y
            t[row | 0x03] = new(combined[i], IndirectX);
            t[row | 0x07] = new(combined[i], ZeroPage);
            t[row | 0x0F] = new(combined[i], Absolute);
            t[row | 0x13] = new(combined[i], IndirectY);
            t[row | 0x17] = new(combined[i], usesX ? ZeroPageY : ZeroPageX);
            t[row | 0x1B] = new(combined[i], AbsoluteY);
            t[row | 0x1F] = new(combined[i], usesX ? AbsoluteY : AbsoluteX);
        }

        t[0x93] = new(SHA, IndirectY);
        t[0x9B] = new(SHS, AbsoluteY);
        t[0x9C] = new(SHY, AbsoluteX);
        t[0x9E] = new(SHX, AbsoluteY);
        t[0x9F] = new(SHA, AbsoluteY);
        t[0xBB] = new(LAS, AbsoluteY);

        t[0x0B] = t[0x2B] = new(ANC, Immediate);
        t[0x4B] = new(ASR, Immediate);
        t[0x6B] = new(ARR, Immediate);
        t[0x8B] = new(ANE, Immediate);
        t[0xAB] = new(LXA, Immediate);
        t[0xCB] = new(SBX, Immediate);
        t[0xEB] = new(SBC, Immediate);

        foreach (int code in (int[])[0x02, 0x12, 0x22, 0x32, 0x42, 0x52, 0x62, 0x72, 0x92, 0xB2, 0xD2, 0xF2])
            t[code] = new(JAM, Special);

        foreach (int code in (int[])[0x1A, 0x3A, 0x5A, 0x7A, 0xDA, 0xFA]) t[code] = new(NOP, Implied);
        foreach (int code in (int[])[0x80, 0x82, 0x89, 0xC2, 0xE2]) t[code] = new(NOP, Immediate);
        foreach (int code in (int[])[0x04, 0x44, 0x64]) t[code] = new(NOP, ZeroPage);
        foreach (int code in (int[])[0x14, 0x34, 0x54, 0x74, 0xD4, 0xF4]) t[code] = new(NOP, ZeroPageX);
        foreach (int code in (int[])[0x1C, 0x3C, 0x5C, 0x7C, 0xDC, 0xFC]) t[code] = new(NOP, AbsoluteX);
        t[0x0C] = new(NOP, Absolute);
        return t;
    }
}
