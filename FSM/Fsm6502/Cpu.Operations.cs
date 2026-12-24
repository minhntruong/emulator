using static Fsm6502.Operation;

namespace Fsm6502;

// The datapath: what instructions compute, without any timing.
public sealed partial class Cpu
{
    // The bits ANE ($8B) ORs into A. They vary between chips and with temperature.
    public byte AneMagic { get; set; } = 0xEE;

    // The bits LXA ($AB) ORs into A. They vary between chips.
    public byte LxaMagic { get; set; } = 0xEE;

    private byte SetNZ(byte value)
    {
        Z = value == 0;
        N = (value & 0x80) != 0;
        return value;
    }

    private bool BranchCondition(Operation operation) => operation switch
    {
        BPL => !N,
        BMI => N,
        BVC => !V,
        BVS => V,
        BCC => !C,
        BCS => C,
        BNE => !Z,
        BEQ => Z,
        _ => throw Unhandled(operation),
    };

    private void ExecuteImplied(Operation operation)
    {
        switch (operation)
        {
            case NOP: break;
            case CLC: C = false; break;
            case SEC: C = true; break;
            case CLI: I = false; break;
            case SEI: I = true; break;
            case CLV: V = false; break;
            case CLD: D = false; break;
            case SED: D = true; break;
            case TAX: X = SetNZ(A); break;
            case TAY: Y = SetNZ(A); break;
            case TXA: A = SetNZ(X); break;
            case TYA: A = SetNZ(Y); break;
            case TSX: X = SetNZ(S); break;
            case TXS: S = X; break;
            case INX: X = SetNZ((byte)(X + 1)); break;
            case INY: Y = SetNZ((byte)(Y + 1)); break;
            case DEX: X = SetNZ((byte)(X - 1)); break;
            case DEY: Y = SetNZ((byte)(Y - 1)); break;
            case ASL or LSR or ROL or ROR: A = Modify(operation, A); break;
            default: throw Unhandled(operation);
        }
    }

    // Carries out an instruction that has read its operand.
    private void ExecuteRead(Operation operation, byte value)
    {
        switch (operation)
        {
            case NOP: break;
            case LDA: A = SetNZ(value); break;
            case LDX: X = SetNZ(value); break;
            case LDY: Y = SetNZ(value); break;
            case AND: A = SetNZ((byte)(A & value)); break;
            case ORA: A = SetNZ((byte)(A | value)); break;
            case EOR: A = SetNZ((byte)(A ^ value)); break;
            case ADC: Add(value); break;
            case SBC: Subtract(value); break;
            case CMP: Compare(A, value); break;
            case CPX: Compare(X, value); break;
            case CPY: Compare(Y, value); break;
            case BIT:
                Z = (A & value) == 0;
                N = (value & 0x80) != 0;
                V = (value & 0x40) != 0;
                break;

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
            default: throw Unhandled(operation);
        }
    }

    // The new value for a read-modify-write instruction.
    private byte Modify(Operation operation, byte value)
    {
        switch (operation)
        {
            case ASL: return SetNZ(ShiftLeft(value, carryIn: false));
            case ROL: return SetNZ(ShiftLeft(value, carryIn: C));
            case LSR: return SetNZ(ShiftRight(value, carryIn: false));
            case ROR: return SetNZ(ShiftRight(value, carryIn: C));
            case INC: return SetNZ((byte)(value + 1));
            case DEC: return SetNZ((byte)(value - 1));

            case SLO: value = ShiftLeft(value, carryIn: false); A = SetNZ((byte)(A | value)); return value;
            case RLA: value = ShiftLeft(value, carryIn: C); A = SetNZ((byte)(A & value)); return value;
            case SRE: value = ShiftRight(value, carryIn: false); A = SetNZ((byte)(A ^ value)); return value;
            case RRA: value = ShiftRight(value, carryIn: C); Add(value); return value;
            case DCP: value--; Compare(A, value); return value;
            case ISB: value++; Subtract(value); return value;
            default: throw Unhandled(operation);
        }
    }

    // The bus cycle of WriteOperand.
    private BusCycle StoreCycle() => _instruction.Operation switch
    {
        STA => BusCycle.Write(_address, A),
        STX => BusCycle.Write(_address, X),
        STY => BusCycle.Write(_address, Y),
        SAX => BusCycle.Write(_address, (byte)(A & X)),
        SHA or SHS => UnstableStoreCycle((byte)(A & X)),
        SHX => UnstableStoreCycle(X),
        SHY => UnstableStoreCycle(Y),
        _ => throw Unhandled(_instruction.Operation),
    };

    // The unstable stores write their value ANDed with the base address's high byte plus one.
    // If indexing crossed a page, that result also replaces the high byte of the address.
    private BusCycle UnstableStoreCycle(byte value)
    {
        value &= (byte)(_baseHigh + 1);
        return BusCycle.Write(_pageCrossed ? Word(value, (byte)_address) : _address, value);
    }

    private byte ShiftLeft(byte value, bool carryIn)
    {
        C = (value & 0x80) != 0;
        return (byte)(value << 1 | (carryIn ? 0x01 : 0));
    }

    private byte ShiftRight(byte value, bool carryIn)
    {
        C = (value & 0x01) != 0;
        return (byte)(value >> 1 | (carryIn ? 0x80 : 0));
    }

    private void Compare(byte register, byte value)
    {
        C = register >= value;
        SetNZ((byte)(register - value));
    }

    private void Add(byte value)
    {
        if (D) AddDecimal(value);
        else AddBinary(value);
    }

    private void Subtract(byte value)
    {
        int borrow = C ? 0 : 1;
        byte a = A;
        AddBinary((byte)~value); // in decimal mode too, all flags are those of the binary subtraction
        if (!D) return;

        int low = (a & 0x0F) - (value & 0x0F) - borrow;
        if (low < 0) low = ((low - 0x06) & 0x0F) - 0x10;
        int difference = (a & 0xF0) - (value & 0xF0) + low;
        if (difference < 0) difference -= 0x60;
        A = (byte)difference;
    }

    private void AddBinary(byte value)
    {
        int sum = A + value + (C ? 1 : 0);
        V = (~(A ^ value) & (A ^ sum) & 0x80) != 0;
        C = sum > 0xFF;
        A = SetNZ((byte)sum);
    }

    private void AddDecimal(byte value)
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

    // ARR: AND and ROR with a piece of the adder mixed in, which shows in C and V.
    private void AndThenRotateRight(byte value)
    {
        byte masked = (byte)(A & value);
        byte rotated = SetNZ((byte)(masked >> 1 | (C ? 0x80 : 0)));
        V = ((masked ^ rotated) & 0x40) != 0;

        if (D)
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

    private static InvalidOperationException Unhandled(Operation operation) =>
        new($"The opcode table has {operation} in a mode that cannot run it.");
}
