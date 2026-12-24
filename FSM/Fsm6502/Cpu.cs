using static Fsm6502.Operation;
using static Fsm6502.State;

namespace Fsm6502;

// An NMOS 6502 built as a finite state machine. One state is one clock cycle, and each cycle has two halves:
// - Output, the bus access of the current state. It has no side effects.
// - Next, the clock edge that ends the cycle. It updates the registers and returns the next state.
//
// There is no cycle counter within an instruction: State alone says where the processor is.
// What the instructions compute is in Cpu.Operations.cs.
public sealed partial class Cpu(IBus bus)
{
    public const ushort NmiVector = 0xFFFA;
    public const ushort ResetVector = 0xFFFC;
    public const ushort IrqVector = 0xFFFE;

    private const byte BreakFlag = 0x10;

    // ---- Registers ----------------------------------------------------------

    public byte A { get; set; }
    public byte X { get; set; }
    public byte Y { get; set; }
    public byte S { get; set; }

    // Set PC only at an instruction boundary.
    public ushort PC { get; set; }

    public bool C { get; set; }
    public bool Z { get; set; }
    public bool I { get; set; }
    public bool D { get; set; }
    public bool V { get; set; }
    public bool N { get; set; }

    // The status register. B and the unused bit read as 1 and ignore writes.
    public byte P
    {
        get => (byte)((C ? 0x01 : 0) | (Z ? 0x02 : 0) | (I ? 0x04 : 0) | (D ? 0x08 : 0) |
                      0x30 | (V ? 0x40 : 0) | (N ? 0x80 : 0));
        set
        {
            C = (value & 0x01) != 0;
            Z = (value & 0x02) != 0;
            I = (value & 0x04) != 0;
            D = (value & 0x08) != 0;
            V = (value & 0x40) != 0;
            N = (value & 0x80) != 0;
        }
    }

    // ---- Internal latches ---------------------------------------------------

    private Instruction _instruction;
    private ushort _address;     // effective address, or the pointer to it, as far as it is known
    private byte _data;          // a byte needed in a later cycle
    private byte _baseHigh;      // high byte of the address before indexing
    private bool _pageCrossed;   // indexing carried out of the low byte
    private bool _nmiLine;
    private bool _nmiPending;    // the edge detector's latch
    private bool _interruptDue;  // the outcome of sampling the interrupt lines

    // ---- Input pins ---------------------------------------------------------

    // The IRQ input, true = asserted (the pin is low). Level triggered.
    public bool IrqLine { get; set; }

    // The NMI input, true = asserted (the pin is low). Triggers when it becomes asserted.
    public bool NmiLine
    {
        get => _nmiLine;
        set
        {
            if (value && !_nmiLine) _nmiPending = true;
            _nmiLine = value;
        }
    }

    // The RDY input. While it is false the processor repeats its current read cycle. Write
    // cycles still complete, as on all NMOS chips.
    public bool Ready { get; set; } = true;

    // ---- Execution state ----------------------------------------------------

    // The state of the coming cycle.
    public State State { get; private set; } = Fetch;

    // The bus access the coming cycle will make.
    public BusCycle NextBusCycle => Output();

    // Clock cycles since the processor was created.
    public long Cycles { get; private set; }

    // The opcode of the current (or last) instruction, and its address.
    public byte Opcode { get; private set; }
    public ushort InstructionAddress { get; private set; }

    // True between instructions (the chip's SYNC output).
    public bool AtInstructionBoundary => State is Fetch or InterruptFetch;

    // ---- Running ------------------------------------------------------------

    // Begins the 7-cycle reset sequence, abandoning whatever was in progress. The following
    // calls to Tick, or one Step, carry it out.
    public void Reset()
    {
        _nmiPending = _interruptDue = false;
        State = ResetFetch;
    }

    // Runs one clock cycle.
    public void Tick()
    {
        Cycles++;

        // This looks at the lines before the bus access, so as the previous cycle left them.
        if (SamplesInterrupts(State)) _interruptDue |= _nmiPending || (IrqLine && !I);

        BusCycle cycle = Output();
        byte data = cycle.Data;
        if (cycle.IsWrite)
        {
            bus.Write(cycle.Address, data);
        }
        else
        {
            bool ready = Ready;
            data = bus.Read(cycle.Address);
            if (!ready) return;
        }
        State = Next(data);
    }

    // Runs to the next instruction boundary: one instruction, one interrupt sequence, a reset,
    // or the rest of an instruction begun with Tick. It returns early when the processor is
    // held by RDY or jammed, so it never hangs. Returns the number of cycles used.
    public int Step()
    {
        int cycles = 0;
        do
        {
            Tick();
            cycles++;
        }
        while (!AtInstructionBoundary && Ready && State != Jammed);
        return cycles;
    }

    // ---- The state machine: outputs -------------------------------------------

    private ushort Stack => (ushort)(0x0100 | S);

    private BusCycle Output()
    {
        switch (State)
        {
            case Fetch or InterruptFetch or ResetFetch:
            case Implied or Immediate:
            case ZeroPageAddress or AbsoluteLow or AbsoluteHigh or PointerAddress:
            case BranchOffset or BranchTaken:
            case JumpLow or JumpHigh or JumpPointerLow or JumpPointerHigh:
            case JsrLow or JsrHigh:
            case RtsOperand or RtsIncrement or RtiOperand or PushOperand or PullOperand:
            case BrkPadding or InterruptOperand or ResetOperand or JamOperand:
                return BusCycle.Read(PC);

            case ZeroPageIndex or PointerIndex or PointerLow or FixAddress:
            case ReadOperand or ModifyRead:
            case JumpIndirectLow:
            case BranchFixPage:
                return BusCycle.Read(_address);

            case PointerHigh or JumpIndirectHigh: // the carry into the high byte is missing: the JMP ($xxFF) bug
                return BusCycle.Read(_address & 0xFF00 | (byte)(_address + 1));

            case WriteOperand:
                return StoreCycle();
            case ModifyWriteOld or ModifyWriteNew:
                return BusCycle.Write(_address, _data);

            case JsrStack or RtsStack or RtiStack or PullStack:
            case RtsPullLow or RtsPullHigh or RtiPullStatus or RtiPullLow or RtiPullHigh or Pull:
            case ResetStackHigh or ResetStackLow or ResetStackStatus:
                return BusCycle.Read(Stack);

            case JsrPushHigh or BrkPushHigh or InterruptPushHigh:
                return BusCycle.Write(Stack, (byte)(PC >> 8));
            case JsrPushLow or BrkPushLow or InterruptPushLow:
                return BusCycle.Write(Stack, (byte)PC);
            case BrkPushStatus:
                return BusCycle.Write(Stack, P);
            case InterruptPushStatus:
                return BusCycle.Write(Stack, (byte)(P & ~BreakFlag));
            case Push:
                return BusCycle.Write(Stack, _instruction.Operation == PHA ? A : P);

            case IrqVectorLow: return BusCycle.Read(IrqVector);
            case IrqVectorHigh: return BusCycle.Read(IrqVector + 1);
            case NmiVectorLow: return BusCycle.Read(NmiVector);
            case NmiVectorHigh: return BusCycle.Read(NmiVector + 1);
            case ResetVectorLow: return BusCycle.Read(ResetVector);
            case ResetVectorHigh: return BusCycle.Read(ResetVector + 1);

            case Jammed: return BusCycle.Read(0xFFFF);

            default: throw new InvalidOperationException($"State {State} has no output.");
        }
    }

    // The interrupt lines are sampled at the start of an instruction's last cycle. A branch does
    // so in BranchOffset, before it is known whether that is the last cycle, and again in
    // BranchFixPage but not in BranchTaken. That is why a taken branch within its page can delay
    // an interrupt by one instruction.
    private static bool SamplesInterrupts(State state) => state is
        Implied or Immediate or ReadOperand or WriteOperand or ModifyWriteNew or
        BranchOffset or BranchFixPage or JumpHigh or JumpIndirectHigh or JsrHigh or
        RtsIncrement or RtiPullHigh or Push or Pull;

    // ---- The state machine: transitions -----------------------------------------

    // data is the byte that was on the data bus in this cycle.
    private State Next(byte data)
    {
        switch (State)
        {
            case Fetch:
                InstructionAddress = PC++;
                Opcode = data;
                _instruction = Instruction.Table[data];
                return _instruction.FirstState;

            // -- Instructions without an address --
            case Implied:
                ExecuteImplied(_instruction.Operation);
                return EndInstruction();
            case Immediate:
                PC++;
                ExecuteRead(_instruction.Operation, data);
                return EndInstruction();

            // -- Effective address --
            case ZeroPageAddress:
                PC++;
                _address = data;
                return _instruction.Mode == Mode.Zpg ? _instruction.OperandState : ZeroPageIndex;
            case ZeroPageIndex:
                _address = (byte)(_address + Index); // stays in page zero
                return _instruction.OperandState;

            case AbsoluteLow:
                PC++;
                _data = data;
                return AbsoluteHigh;
            case AbsoluteHigh:
                PC++;
                _address = Word(data, _data);
                return _instruction.Mode == Mode.Abs ? _instruction.OperandState : AddIndex();

            case PointerAddress:
                PC++;
                _address = data;
                return _instruction.Mode == Mode.InX ? PointerIndex : PointerLow;
            case PointerIndex:
                _address = (byte)(_address + X); // stays in page zero
                return PointerLow;
            case PointerLow:
                _data = data;
                return PointerHigh;
            case PointerHigh:
                _address = Word(data, _data);
                return _instruction.Mode == Mode.InX ? _instruction.OperandState : AddIndex();

            case FixAddress:
                if (_pageCrossed) _address += 0x0100;
                return _instruction.OperandState;

            // -- Memory operand --
            case ReadOperand:
                ExecuteRead(_instruction.Operation, data);
                return EndInstruction();
            case WriteOperand:
                if (_instruction.Operation == SHS) S = (byte)(A & X);
                return EndInstruction();
            case ModifyRead:
                _data = data;
                return ModifyWriteOld;
            case ModifyWriteOld:
                _data = Modify(_instruction.Operation, _data);
                return ModifyWriteNew;
            case ModifyWriteNew:
                return EndInstruction();

            // -- Branches --
            case BranchOffset:
                PC++;
                _data = data;
                return BranchCondition(_instruction.Operation) ? BranchTaken : EndInstruction();
            case BranchTaken:
                ushort target = (ushort)(PC + (sbyte)_data);
                _address = (ushort)(PC & 0xFF00 | target & 0x00FF);
                PC = target;
                return _address == target ? EndInstruction() : BranchFixPage;
            case BranchFixPage:
                return EndInstruction();

            // -- JMP --
            case JumpLow:
                PC++;
                _data = data;
                return JumpHigh;
            case JumpHigh:
                PC = Word(data, _data);
                return EndInstruction();
            case JumpPointerLow:
                PC++;
                _data = data;
                return JumpPointerHigh;
            case JumpPointerHigh:
                PC++;
                _address = Word(data, _data);
                return JumpIndirectLow;
            case JumpIndirectLow:
                _data = data;
                return JumpIndirectHigh;
            case JumpIndirectHigh:
                PC = Word(data, _data);
                return EndInstruction();

            // -- JSR: pushes the address of its own last byte, then reads it --
            case JsrLow:
                PC++;
                _data = data;
                return JsrStack;
            case JsrStack:
                return JsrPushHigh;
            case JsrPushHigh:
                S--;
                return JsrPushLow;
            case JsrPushLow:
                S--;
                return JsrHigh;
            case JsrHigh:
                PC = Word(data, _data);
                return EndInstruction();

            // -- RTS --
            case RtsOperand:
                return RtsStack;
            case RtsStack:
                S++;
                return RtsPullLow;
            case RtsPullLow:
                S++;
                _data = data;
                return RtsPullHigh;
            case RtsPullHigh:
                PC = Word(data, _data);
                return RtsIncrement;
            case RtsIncrement:
                PC++;
                return EndInstruction();

            // -- RTI --
            case RtiOperand:
                return RtiStack;
            case RtiStack:
                S++;
                return RtiPullStatus;
            case RtiPullStatus:
                S++;
                P = data;
                return RtiPullLow;
            case RtiPullLow:
                S++;
                _data = data;
                return RtiPullHigh;
            case RtiPullHigh:
                PC = Word(data, _data);
                return EndInstruction();

            // -- PHA, PHP, PLA, PLP --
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
            case Pull:
                if (_instruction.Operation == PLA) A = SetNZ(data);
                else P = data;
                return EndInstruction();

            // -- BRK --
            case BrkPadding:
                PC++;
                return BrkPushHigh;
            case BrkPushHigh:
                S--;
                return BrkPushLow;
            case BrkPushLow:
                S--;
                return BrkPushStatus;
            case BrkPushStatus:
                S--;
                return ChooseVector();

            // -- IRQ and NMI --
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
            case InterruptPushStatus:
                S--;
                return ChooseVector();

            // -- Vectors --
            case IrqVectorLow:
                I = true;
                _data = data;
                return IrqVectorHigh;
            case NmiVectorLow:
                I = true;
                _data = data;
                return NmiVectorHigh;
            case ResetVectorLow:
                I = true;
                _data = data;
                return ResetVectorHigh;
            case IrqVectorHigh or NmiVectorHigh or ResetVectorHigh:
                PC = Word(data, _data);
                return Fetch;

            // -- Reset --
            case ResetFetch:
                return ResetOperand;
            case ResetOperand:
                return ResetStackHigh;
            case ResetStackHigh:
                S--;
                return ResetStackLow;
            case ResetStackLow:
                S--;
                return ResetStackStatus;
            case ResetStackStatus:
                S--;
                return ResetVectorLow;

            // -- JAM --
            case JamOperand:
                return Jammed;
            case Jammed:
                return Jammed;

            default: throw new InvalidOperationException($"State {State} has no transition.");
        }
    }

    private State EndInstruction()
    {
        if (!_interruptDue) return Fetch;
        _interruptDue = false;
        return InterruptFetch;
    }

    // The vector is chosen only after the pushes, so a late NMI takes over an IRQ or a BRK.
    private State ChooseVector()
    {
        if (!_nmiPending) return IrqVectorLow;
        _nmiPending = false;
        return NmiVectorLow;
    }

    // Adds the index to the low byte of the address. Only a read that stays in its page can do
    // without the cycle that corrects the high byte.
    private State AddIndex()
    {
        int low = (byte)_address + Index;
        _baseHigh = (byte)(_address >> 8);
        _pageCrossed = low > 0xFF;
        _address = Word(_baseHigh, (byte)low);
        return _pageCrossed || _instruction.OperandState != ReadOperand ? FixAddress : ReadOperand;
    }

    private byte Index => _instruction.Mode is Mode.ZpX or Mode.AbX ? X : Y;

    private static ushort Word(byte high, byte low) => (ushort)(high << 8 | low);
}
