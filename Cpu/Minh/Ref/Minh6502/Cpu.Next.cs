using static Minh6502.State;

namespace Minh6502;

// The second half of a cycle: update the registers and return the state that follows.
//
//   Next
//     NextOfData        NextOfSimple, NextOfAddress, NextOfOperand
//     NextOfFlow        NextOfBranch, NextOfJump, NextOfSubroutine   (Cpu.Flow.cs)
//     NextOfSystem      NextOfPushPull, NextOfInterrupt, NextOfReset (Cpu.Flow.cs)
public partial class Cpu
{
    private State Next() => State switch
    {
        <= ModifyWriteNew => NextOfData(),
        <= RtiPullHigh => NextOfFlow(),
        _ => NextOfSystem(),
    };

    private State NextOfData() => State switch
    {
        <= Immediate => NextOfSimple(),
        <= FixAddress => NextOfAddress(),
        _ => NextOfOperand(),
    };

    // ---- Fetch, and instructions without an address ----

    private State NextOfSimple() => State switch
    {
        Fetch => Decode(),
        Implied => FinishImplied(),
        _ => FinishImmediate(),
    };

    private State Decode()
    {
        PC++;
        _instruction = Instruction.Table[_input];
        return _instruction.FirstState;
    }

    private State FinishImplied()
    {
        ExecuteImplied();
        return EndInstruction();
    }

    private State FinishImmediate()
    {
        PC++;
        return FinishRead();
    }

    private State FinishRead()
    {
        ExecuteRead();
        return EndInstruction();
    }

    private State EndInstruction()
    {
        if (!_interruptDue) return Fetch;
        _interruptDue = false;
        return InterruptFetch;
    }

    // ---- Effective address ----

    private State NextOfAddress() => State switch
    {
        <= AbsoluteHigh => NextOfDirect(),
        <= PointerHigh => NextOfPointer(),
        _ => CorrectHighByte(),
    };

    private State NextOfDirect() => State switch
    {
        <= ZeroPageIndex => NextOfZeroPage(),
        _ => NextOfAbsolute(),
    };

    private State NextOfZeroPage()
    {
        if (State == ZeroPageIndex)
        {
            _address = (byte)(_address + Index); // stays in page zero
            return BeginOperand();
        }

        PC++;
        _address = _input;
        return _instruction.Mode == Mode.Zpg ? BeginOperand() : ZeroPageIndex;
    }

    private State NextOfAbsolute()
    {
        PC++;
        if (State == AbsoluteLow)
        {
            _data = _input;
            return AbsoluteHigh;
        }

        _address = InputWord;
        return _instruction.Mode == Mode.Abs ? BeginOperand() : AddIndex();
    }

    private State NextOfPointer()
    {
        switch (State)
        {
            case PointerAddress:
                PC++;
                _address = _input;
                return _instruction.Mode == Mode.InX ? PointerIndex : PointerLow;
            case PointerIndex:
                _address = (byte)(_address + X); // stays in page zero
                return PointerLow;
            case PointerLow:
                _data = _input;
                return PointerHigh;
            default:
                _address = InputWord;
                return _instruction.Mode == Mode.InX ? BeginOperand() : AddIndex();
        }
    }

    private byte Index => _instruction.Mode is Mode.ZpX or Mode.AbX ? X : Y;

    // Adds the index to the low byte of the address. Only a read that stays in its page can do
    // without the cycle that corrects the high byte.
    private State AddIndex()
    {
        int low = (byte)_address + Index;
        _baseHigh = (byte)(_address >> 8);
        _pageCrossed = low > 0xFF;
        _address = (ushort)(_address & 0xFF00 | (byte)low);
        return _pageCrossed || _instruction.OperandState != ReadOperand ? FixAddress : ReadOperand;
    }

    private State CorrectHighByte()
    {
        if (_pageCrossed) _address += 0x0100;
        return BeginOperand();
    }

    // ---- Memory operand ----

    private State BeginOperand()
    {
        if (_instruction.OperandState == WriteOperand) PrepareStore();
        return _instruction.OperandState;
    }

    private State NextOfOperand()
    {
        switch (State)
        {
            case ReadOperand:
                return FinishRead();
            case ModifyRead:
                _data = _input;
                return ModifyWriteOld;
            case ModifyWriteOld:
                Modify();
                return ModifyWriteNew;
            default: // WriteOperand, ModifyWriteNew
                return EndInstruction();
        }
    }
}
