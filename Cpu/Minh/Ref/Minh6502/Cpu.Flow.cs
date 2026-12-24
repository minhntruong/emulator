using static Minh6502.State;

namespace Minh6502;

// The states that follow in branches, jumps, subroutines, stack instructions and interrupts.
public partial class Cpu
{
    private State NextOfFlow() => State switch
    {
        <= BranchFixPage => NextOfBranch(),
        <= JumpIndirectHigh => NextOfJump(),
        _ => NextOfSubroutine(),
    };

    // ---- Branches ----

    private State NextOfBranch() => State switch
    {
        BranchOffset => DecideBranch(),
        BranchTaken => TakeBranch(),
        _ => EndInstruction(),
    };

    private State DecideBranch()
    {
        PC++;
        _data = _input;
        return BranchCondition() ? BranchTaken : EndInstruction();
    }

    private State TakeBranch()
    {
        ushort target = (ushort)(PC + (sbyte)_data);
        _address = (ushort)(PC & 0xFF00 | target & 0x00FF);
        PC = target;
        return _address == target ? EndInstruction() : BranchFixPage;
    }

    private bool BranchCondition() => _instruction.Operation switch
    {
        Operation.BPL => !N,
        Operation.BMI => N,
        Operation.BVC => !V,
        Operation.BVS => V,
        Operation.BCC => !C,
        Operation.BCS => C,
        Operation.BNE => !Z,
        _ => Z, // BEQ
    };

    // ---- JMP ----

    private State NextOfJump()
    {
        switch (State)
        {
            case JumpLow:
                PC++;
                _data = _input;
                return JumpHigh;
            case JumpPointerLow:
                PC++;
                _data = _input;
                return JumpPointerHigh;
            case JumpPointerHigh:
                PC++;
                _address = InputWord;
                return JumpIndirectLow;
            case JumpIndirectLow:
                _data = _input;
                return JumpIndirectHigh;
            default: // JumpHigh, JumpIndirectHigh
                return EndWithJump();
        }
    }

    private State EndWithJump()
    {
        PC = InputWord;
        return EndInstruction();
    }

    // ---- JSR, RTS, RTI ----

    private State NextOfSubroutine() => State switch
    {
        <= JsrHigh => NextOfJsr(),
        <= RtsIncrement => NextOfRts(),
        _ => NextOfRti(),
    };

    // JSR pushes the address of its own last byte, then reads it.
    private State NextOfJsr()
    {
        switch (State)
        {
            case JsrLow:
                PC++;
                _data = _input;
                return JsrStack;
            case JsrStack:
                return JsrPushHigh;
            case JsrPushHigh:
                S--;
                return JsrPushLow;
            case JsrPushLow:
                S--;
                return JsrHigh;
            default:
                return EndWithJump();
        }
    }

    private State NextOfRts()
    {
        switch (State)
        {
            case RtsOperand:
                return RtsStack;
            case RtsStack:
                S++;
                return RtsPullLow;
            case RtsPullLow:
                S++;
                _data = _input;
                return RtsPullHigh;
            case RtsPullHigh:
                PC = InputWord;
                return RtsIncrement;
            default:
                PC++;
                return EndInstruction();
        }
    }

    private State NextOfRti()
    {
        switch (State)
        {
            case RtiOperand:
                return RtiStack;
            case RtiStack:
                S++;
                return RtiPullStatus;
            case RtiPullStatus:
                S++;
                P = _input;
                return RtiPullLow;
            case RtiPullLow:
                S++;
                _data = _input;
                return RtiPullHigh;
            default:
                return EndWithJump();
        }
    }

    // ---- Stack instructions, interrupts and reset ----

    private State NextOfSystem() => State switch
    {
        <= Pull => NextOfPushPull(),
        <= ResetVectorHigh => NextOfInterrupt(),
        _ => NextOfReset(),
    };

    private State NextOfPushPull()
    {
        switch (State)
        {
            case PushOperand:
                return Push;
            case Push:
                S--;
                return EndInstruction();
            case PullOperand:
                return PullStack;
            case PullStack:
                S++;
                return Pull;
            default:
                return FinishPull();
        }
    }

    private State FinishPull()
    {
        if (_instruction.Operation == Operation.PLA) A = SetNZ(_input);
        else P = _input;
        return EndInstruction();
    }

    private State NextOfInterrupt() => State switch
    {
        <= BrkPushStatus => NextOfBrk(),
        <= InterruptPushStatus => NextOfHardwareInterrupt(),
        _ => NextOfVector(),
    };

    private State NextOfBrk()
    {
        switch (State)
        {
            case BrkPadding:
                PC++;
                return BrkPushHigh;
            case BrkPushHigh:
                S--;
                return BrkPushLow;
            case BrkPushLow:
                S--;
                return BrkPushStatus;
            default:
                S--;
                return ChooseVector();
        }
    }

    private State NextOfHardwareInterrupt()
    {
        switch (State)
        {
            case InterruptFetch:
                return InterruptOperand;
            case InterruptOperand:
                return InterruptPushHigh;
            case InterruptPushHigh:
                S--;
                return InterruptPushLow;
            case InterruptPushLow:
                S--;
                return InterruptPushStatus;
            default:
                S--;
                return ChooseVector();
        }
    }

    // The vector is chosen only after the pushes, so a late NMI takes over an IRQ or a BRK.
    private State ChooseVector()
    {
        if (!Pins.NmiPending) return IrqVectorLow;
        Pins.NmiPending = false;
        return NmiVectorLow;
    }

    private State NextOfVector()
    {
        if (State is IrqVectorHigh or NmiVectorHigh or ResetVectorHigh)
        {
            PC = InputWord;
            return Fetch;
        }

        I = true;
        _data = _input;
        return State switch
        {
            IrqVectorLow => IrqVectorHigh,
            NmiVectorLow => NmiVectorHigh,
            _ => ResetVectorHigh,
        };
    }

    // Reset goes through the pushes of an interrupt with writing disabled, so only S changes.
    private State NextOfReset()
    {
        if (State is ResetStackHigh or ResetStackLow or ResetStackStatus) S--;
        return State switch
        {
            ResetFetch => ResetOperand,
            ResetOperand => ResetStackHigh,
            ResetStackHigh => ResetStackLow,
            ResetStackLow => ResetStackStatus,
            ResetStackStatus => ResetVectorLow,
            _ => Jammed, // JamOperand, Jammed
        };
    }
}
