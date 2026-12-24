using static Minh6502.State;

namespace Minh6502;

// How the CPU uses its pins: what each state puts on them, and when it looks at the inputs.
public partial class Cpu
{
    // ---- Address, data and R/W pins ----

    private const byte BreakFlag = 0x10;

    private void DrivePins()
    {
        Pins.Address = AddressOut();
        Pins.IsWrite = IsWriteState();
        if (Pins.IsWrite) Pins.Data = DataOut();
    }

    private ushort AddressOut() => State switch
    {
        ZeroPageIndex or PointerIndex or PointerLow or FixAddress => _address,
        >= ReadOperand and <= ModifyWriteNew => _address,
        BranchFixPage or JumpIndirectLow => _address,

        // The carry into the high byte is missing: the JMP ($xxFF) bug.
        PointerHigh or JumpIndirectHigh => (ushort)(_address & 0xFF00 | (byte)(_address + 1)),

        >= IrqVectorLow and <= Jammed => SpecialAddress(),
        _ => StackOrProgramAddress(),
    };

    private ushort SpecialAddress() => State switch
    {
        IrqVectorLow => IrqVector,
        IrqVectorHigh => IrqVector + 1,
        NmiVectorLow => NmiVector,
        NmiVectorHigh => NmiVector + 1,
        ResetVectorLow => ResetVector,
        ResetVectorHigh => ResetVector + 1,
        ResetStackHigh or ResetStackLow or ResetStackStatus => (ushort)(0x0100 | S),
        Jammed => 0xFFFF,
        _ => PC, // ResetFetch, ResetOperand, JamOperand
    };

    private ushort StackOrProgramAddress() => State switch
    {
        JsrStack or JsrPushHigh or JsrPushLow => (ushort)(0x0100 | S),
        >= RtsStack and <= RtsPullHigh => (ushort)(0x0100 | S),
        >= RtiStack and <= RtiPullHigh => (ushort)(0x0100 | S),
        Push or PullStack or Pull => (ushort)(0x0100 | S),
        >= BrkPushHigh and <= BrkPushStatus => (ushort)(0x0100 | S),
        >= InterruptPushHigh and <= InterruptPushStatus => (ushort)(0x0100 | S),
        _ => PC,
    };

    private bool IsWriteState() => State is
        WriteOperand or ModifyWriteOld or ModifyWriteNew or
        JsrPushHigh or JsrPushLow or Push or
        BrkPushHigh or BrkPushLow or BrkPushStatus or
        InterruptPushHigh or InterruptPushLow or InterruptPushStatus;

    private byte DataOut() => State switch
    {
        JsrPushHigh or BrkPushHigh or InterruptPushHigh => (byte)(PC >> 8),
        JsrPushLow or BrkPushLow or InterruptPushLow => (byte)PC,
        Push when _instruction.Operation == Operation.PHA => A,
        Push or BrkPushStatus => P,
        InterruptPushStatus => (byte)(P & ~BreakFlag),
        _ => _data, // WriteOperand, ModifyWriteOld, ModifyWriteNew
    };

    // ---- Reset and interrupt pins ----

    private void TakeReset()
    {
        if (!Pins.ResetPending) return;
        Pins.ResetPending = _interruptDue = false;
        State = ResetFetch;
    }

    private void SampleInterrupts()
    {
        if (IsSamplingState()) _interruptDue |= Pins.NmiPending || (Pins.IrqLine && !I);
    }

    // The interrupt lines are sampled at the start of an instruction's last cycle. A branch does
    // so in BranchOffset, before it is known whether that is the last cycle, and again in
    // BranchFixPage but not in BranchTaken. That is why a taken branch within its page can delay
    // an interrupt by one instruction.
    private bool IsSamplingState() => State is
        Implied or Immediate or ReadOperand or WriteOperand or ModifyWriteNew or
        BranchOffset or BranchFixPage or JumpHigh or JumpIndirectHigh or JsrHigh or
        RtsIncrement or RtiPullHigh or Push or Pull;
}
