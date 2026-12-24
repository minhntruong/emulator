using static Minh6502.Operation;

namespace Minh6502;

// What the instructions compute, without any timing. An operand that was read is in _input;
// a value to be written, or modified in place, is in _data.
public partial class Cpu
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

    // ---- Implied and accumulator ----

    private void ExecuteImplied()
    {
        if (_instruction.Operation <= ROR) ShiftAccumulator();
        else if (_instruction.Operation <= TXS) SetFlagOrS();
        else TransferOrCount();
    }

    private void ShiftAccumulator()
    {
        _data = A;
        Modify();
        A = _data;
    }

    // The instructions that leave N and Z alone.
    private void SetFlagOrS()
    {
        switch (_instruction.Operation)
        {
            case CLC: C = false; break;
            case SEC: C = true; break;
            case CLI: I = false; break;
            case SEI: I = true; break;
            case CLV: V = false; break;
            case CLD: D = false; break;
            case SED: D = true; break;
            case TXS: S = X; break;
            default: break; // NOP
        }
    }

    private void TransferOrCount()
    {
        byte value = SetNZ(TransferSource());
        switch (_instruction.Operation)
        {
            case TXA or TYA: A = value; break;
            case TAY or INY or DEY: Y = value; break;
            default: X = value; break;
        }
    }

    private byte TransferSource() => _instruction.Operation switch
    {
        TAX or TAY => A,
        TXA => X,
        TYA => Y,
        TSX => S,
        INX => (byte)(X + 1),
        INY => (byte)(Y + 1),
        DEX => (byte)(X - 1),
        _ => (byte)(Y - 1), // DEY
    };

    // ---- Instructions that read an operand ----

    private void ExecuteRead()
    {
        if (_instruction.Operation <= EOR) LoadOrLogic();
        else if (_instruction.Operation <= BIT) CalculateOrCompare();
        else if (_instruction.Operation <= SBX) ExecuteUndocumentedRead();
        // What is left is NOP.
    }

    private void LoadOrLogic()
    {
        byte value = SetNZ(LoadOrLogicResult());
        switch (_instruction.Operation)
        {
            case LDX: X = value; break;
            case LDY: Y = value; break;
            default: A = value; break;
        }
    }

    private byte LoadOrLogicResult() => _instruction.Operation switch
    {
        AND => (byte)(A & _input),
        ORA => (byte)(A | _input),
        EOR => (byte)(A ^ _input),
        _ => _input,
    };

    private void CalculateOrCompare()
    {
        if (_instruction.Operation <= SBC) AddOrSubtract();
        else if (_instruction.Operation <= CPY) CompareRegister();
        else TestBits();
    }

    private void AddOrSubtract()
    {
        if (_instruction.Operation == ADC) Add(_input);
        else Subtract(_input);
    }

    private void CompareRegister() => Compare(_instruction.Operation switch { CMP => A, CPX => X, _ => Y }, _input);

    private void TestBits()
    {
        Z = (A & _input) == 0;
        N = (_input & 0x80) != 0;
        V = (_input & 0x40) != 0;
    }

    // ---- Undocumented instructions that read an operand ----

    private void ExecuteUndocumentedRead()
    {
        if (_instruction.Operation <= LAS) LoadSeveral();
        else if (_instruction.Operation <= ARR) AndThenMore();
        else CombineAWithX();
    }

    private void LoadSeveral()
    {
        bool isLas = _instruction.Operation == LAS;
        A = X = SetNZ((byte)(isLas ? _input & S : _input));
        if (isLas) S = A;
    }

    // ANC, ASR and ARR begin like AND.
    private void AndThenMore()
    {
        A &= _input;
        if (_instruction.Operation == ANC) CopyNToC();
        else if (_instruction.Operation == ASR) ShiftAccumulatorRight();
        else RotateThroughAdder();
    }

    private void CopyNToC()
    {
        SetNZ(A);
        C = N;
    }

    private void ShiftAccumulatorRight()
    {
        C = (A & 0x01) != 0;
        A = SetNZ((byte)(A >> 1));
    }

    // ARR: ROR with a piece of the adder mixed in, which shows in C and V.
    private void RotateThroughAdder()
    {
        byte before = A;
        A = SetNZ((byte)(before >> 1 | (C ? 0x80 : 0)));
        V = ((before ^ A) & 0x40) != 0;
        C = (A & 0x40) != 0;
        if (D) CorrectRotatedDecimal(before);
    }

    private void CorrectRotatedDecimal(byte before)
    {
        int low = before & 0x0F, high = before >> 4;
        if (low + (low & 1) > 5) A = (byte)(A & 0xF0 | (A + 0x06) & 0x0F);
        C = high + (high & 1) > 5;
        if (C) A += 0x60;
    }

    private void CombineAWithX()
    {
        if (_instruction.Operation == SBX) SubtractFromAAndX();
        else LoadUnstable();
    }

    private void SubtractFromAAndX()
    {
        byte masked = (byte)(A & X);
        Compare(masked, _input);
        X = (byte)(masked - _input);
    }

    private void LoadUnstable()
    {
        bool isAne = _instruction.Operation == ANE;
        A = SetNZ((byte)(isAne ? (A | AneMagic) & X & _input : (A | LxaMagic) & _input));
        if (!isAne) X = A;
    }

    // ---- Stores ----

    // Puts the value to write in _data.
    private void PrepareStore()
    {
        _data = StoreValue();
        if (_instruction.Operation == SHS) S = _data;
        if (_instruction.Operation >= SHA) MaskWithHighByte();
    }

    private byte StoreValue() => _instruction.Operation switch
    {
        STA => A,
        STX or SHX => X,
        STY or SHY => Y,
        _ => (byte)(A & X), // SAX, SHA, SHS
    };

    // The unstable stores write their value ANDed with the base address's high byte plus one.
    // If indexing crossed a page, that result also replaces the high byte of the address.
    private void MaskWithHighByte()
    {
        _data &= (byte)(_baseHigh + 1);
        if (_pageCrossed) _address = (ushort)(_data << 8 | _address & 0x00FF);
    }

    // ---- Read-modify-write: _data is replaced by its new value ----

    private void Modify()
    {
        if (_instruction.Operation <= DEC) ModifyOnly();
        else if (_instruction.Operation <= RRA) ShiftAndCombine();
        else CountAndCompare();
    }

    private void ModifyOnly()
    {
        if (_instruction.Operation == INC) _data++;
        else if (_instruction.Operation == DEC) _data--;
        else Shift();
        SetNZ(_data);
    }

    private void ShiftAndCombine()
    {
        Shift();
        if (_instruction.Operation == RRA) Add(_data);
        else CombineWithA();
    }

    private void CombineWithA() => A = SetNZ((byte)(_instruction.Operation switch
    {
        SLO => A | _data,
        RLA => A & _data,
        _ => A ^ _data, // SRE
    }));

    private void CountAndCompare()
    {
        if (_instruction.Operation == DCP) Compare(A, --_data);
        else Subtract(++_data); // ISB
    }

    private void Shift()
    {
        bool carryIn = C && _instruction.Operation is ROL or RLA or ROR or RRA;
        if (_instruction.Operation is ASL or SLO or ROL or RLA) ShiftLeft(carryIn);
        else ShiftRight(carryIn);
    }

    private void ShiftLeft(bool carryIn)
    {
        C = (_data & 0x80) != 0;
        _data = (byte)(_data << 1 | (carryIn ? 0x01 : 0));
    }

    private void ShiftRight(bool carryIn)
    {
        C = (_data & 0x01) != 0;
        _data = (byte)(_data >> 1 | (carryIn ? 0x80 : 0));
    }

    // ---- Arithmetic ----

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
        if (D) SubtractDecimal(value);
        else AddBinary((byte)~value);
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

    private void SubtractDecimal(byte value)
    {
        byte difference = DecimalDifference(value);
        AddBinary((byte)~value); // all flags are those of the binary subtraction
        A = difference;
    }

    private byte DecimalDifference(byte value)
    {
        int low = (A & 0x0F) - (value & 0x0F) - (C ? 0 : 1);
        if (low < 0) low = ((low - 0x06) & 0x0F) - 0x10;
        int difference = (A & 0xF0) - (value & 0xF0) + low;
        if (difference < 0) difference -= 0x60;
        return (byte)difference;
    }
}
