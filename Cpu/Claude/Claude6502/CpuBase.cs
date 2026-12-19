using static Claude6502.AddressingMode;
using static Claude6502.Operation;

namespace Claude6502;

// Everything the members of the 6502 family have in common: registers, the cycle
// sequencer, the documented instructions, interrupts, reset and RDY. Derived classes
// supply the opcode table and override the points where the chips differ.
// - Tick runs one clock cycle, which is one bus access. It performs the access
//   prepared by the previous cycle, then works out the next one. All state between cycles is
//   in fields, so execution can stop after any cycle,
// - AddressBus and IsWriteCycle describe the coming cycle before it happens.
public abstract class CpuBase
{
    public const ushort NmiVector = 0xFFFA;
    public const ushort ResetVector = 0xFFFC;
    public const ushort IrqVector = 0xFFFE;

    private const byte BreakFlag = 0x10;

    private enum Stage : byte
    {
        Fetch,     // the coming cycle reads an opcode
        Address,   // working out the effective address, or a Special sequence
        Operand,   // accessing the effective address
        Branch,    // a taken branch, after its offset was read
        Interrupt, // IRQ or NMI
        Reset,
        Halted,    // JAM or STP: only a reset helps
    }

    private readonly IBus _bus;
    private readonly Instruction[] _instructions;

    private Stage _stage;
    private int _step;             // cycles completed in this stage
    private Instruction _instruction;

    private ushort _nextAddress;   // the coming bus access, except for opcode fetches (see AddressBus)
    private bool _pollNext;        // the coming cycle samples the interrupt lines
    private bool _advancePC;       // the coming cycle increments PC

    private ushort _effectiveAddress;
    private ushort _branchTarget;
    private bool _branchRereadsPC; // crossing a page reads PC again, not the uncorrected target
    private byte _operand;         // what Modify, or decimal arithmetic with an extra cycle, works on
    private bool _decimalCycleDone;

    private bool _nmiLine;
    private bool _nmiPending;      // the edge detector's latch
    private bool _interruptDue;    // start an interrupt sequence instead of the next instruction

    protected CpuBase(IBus bus, Instruction[] instructions)
    {
        ArgumentNullException.ThrowIfNull(bus);
        if (instructions.Length != 256)
            throw new ArgumentException("An opcode table needs 256 entries.", nameof(instructions));
        _bus = bus;
        _instructions = instructions;
    }

    // ---- Registers ----------------------------------------------------------

    public byte A { get; set; }
    public byte X { get; set; }
    public byte Y { get; set; }
    public byte S { get; set; }

    /// <summary>The program counter. Set it only at an instruction boundary.</summary>
    public ushort PC { get; set; }

    public bool C { get; set; }
    public bool Z { get; set; }
    public bool I { get; set; }
    public bool D { get; set; }
    public bool V { get; set; }
    public bool N { get; set; }

    /// <summary>The status register. B and the unused bit read as 1 and ignore writes.</summary>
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

    // ---- Pins ---------------------------------------------------------------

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

    // The RDY input. While it is false the processor repeats its current read cycle. NMOS
    // chips still complete write cycles; see ReadyStopsWrites.
    public bool Ready { get; set; } = true;

    // The address the coming cycle will access.
    public ushort AddressBus => _stage == Stage.Fetch ? PC : _nextAddress;

    // True if the coming cycle writes.
    public bool IsWriteCycle { get; private set; }

    // The byte last read, or the byte about to be written if IsWriteCycle.
    public byte DataBus { get; private set; }

    // ---- Execution state ----------------------------------------------------

    // Clock cycles since the processor was created.
    public long Cycles { get; private set; }

    // True between instructions: the last one is complete, and the coming cycle fetches an
    // opcode (the chip's SYNC output).
    public bool AtInstructionBoundary => _stage == Stage.Fetch;

    // The address of the current (or last) instruction's opcode.
    public ushort InstructionAddress { get; private set; }

    // The opcode of the current (or last) instruction.
    public byte Opcode { get; private set; }

    // The processor stopped (JAM or STP) and needs a Reset.
    public bool Halted => _stage == Stage.Halted;

    // The processor sits in WAI, waiting for an interrupt (65C02 only).
    public bool Waiting { get; private set; }

    // ---- Running ------------------------------------------------------------

    // Begins the 7-cycle reset sequence, abandoning whatever was in progress. The
    // following calls to Tick, or one Step, carry it out.
    public void Reset()
    {
        _nmiPending = _interruptDue = _advancePC = Waiting = false;
        Enter(Stage.Reset);
        PrepareRead(PC);
    }

    // Runs one clock cycle.
    public void Tick()
    {
        Cycles++;
        if (_pollNext) PollInterrupts();

        if (!Ready && (!IsWriteCycle || ReadyStopsWrites))
        {
            if (!IsWriteCycle) _bus.Read(AddressBus);
            return;
        }

        if (IsWriteCycle) _bus.Write(AddressBus, DataBus);
        else DataBus = _bus.Read(AddressBus);

        if (_advancePC) PC++;
        _advancePC = false;
        _step++;
        switch (_stage)
        {
            case Stage.Fetch: FinishFetch(); break;
            case Stage.Address: StepAddress(); break;
            case Stage.Operand: StepOperand(); break;
            case Stage.Branch: StepBranch(); break;
            case Stage.Interrupt: StepInterrupt(hardware: true); break;
            case Stage.Reset: StepReset(); break;
            case Stage.Halted: break; // keeps reading the same address
        }
    }

    // Runs to the next instruction boundary: one instruction, one interrupt sequence, a
    // reset, or the rest of an instruction that was begun with Tick. It returns
    // early when the processor is held by RDY, waiting or halted, so it never hangs.
    // Returns the number of cycles used.
    public int Step()
    {
        int cycles = 0;
        do
        {
            Tick();
            cycles++;
        }
        while (!AtInstructionBoundary && Ready && !Waiting && !Halted);
        return cycles;
    }

    // ---- Where the chips differ ----------------------------------------------

    // False if D is only a flag and arithmetic is always binary.
    protected virtual bool HasDecimalMode => true;

    // True if ADC and SBC need one more cycle in decimal mode.
    protected virtual bool DecimalTakesExtraCycle => false;

    // True if interrupts, BRK and reset clear D.
    protected virtual bool InterruptsClearDecimal => false;

    // True if an NMI that arrives during BRK steals its vector, so that the BRK is lost.
    protected virtual bool NmiCanHijackBrk => true;

    // True if RDY also stops write cycles.
    protected virtual bool ReadyStopsWrites => false;

    // True if the third cycle of a taken branch samples the interrupt lines. If not, a branch within
    // its page delays an interrupt that arrives during its second cycle by one instruction.
    protected virtual bool BranchPollsInThirdCycle => false;

    // True if read-modify-write writes the old value back before the new one; false if it reads twice.
    protected virtual bool ModifyWritesTwice => true;

    // The address read by the cycle that corrects an indexed address. unfixed is the
    // address with the index added to its low byte only.
    protected virtual ushort FixupAddress(ushort unfixed) => unfixed;

    // The address read by the extra cycle of decimal arithmetic.
    protected virtual ushort DecimalCycleAddress(ushort effectiveAddress) => effectiveAddress;

    // Whether an indexed instruction spends a cycle on correcting the address's high byte.
    protected virtual bool NeedsFixupCycle(Instruction instruction, bool pageCrossed) =>
        pageCrossed || instruction.Access != MemoryAccess.Read;

    // ADC with D set. Must set A, C, Z, V and N.
    protected abstract void AddDecimal(byte value);

    // SBC with D set. Must set A, C, Z, V and N.
    protected abstract void SubtractDecimal(byte value);

    // Runs the Special sequences that are not common to the family. It is called
    // after each cycle; step is the number of cycles completed, with 1 for the
    // opcode fetch. It must prepare the next cycle or finish the instruction.
    protected abstract void StepSpecial(Operation operation, int step);

    // ---- Building blocks for sequences ----------------------------------------

    // Makes the coming cycle a read.
    // - address, The address to read.
    // - last, This is the instruction's last cycle, which is when interrupts are sampled.
    protected void PrepareRead(ushort address, bool last = false)
    {
        _nextAddress = address;
        IsWriteCycle = false;
        _pollNext = last;
    }

    // Makes the coming cycle read the next instruction byte and increment PC.
    protected void PrepareFetch(bool last = false)
    {
        PrepareRead(PC, last);
        _advancePC = true;
    }

    // Makes the coming cycle a write.
    protected void PrepareWrite(ushort address, byte value, bool last = false)
    {
        _nextAddress = address;
        DataBus = value;
        IsWriteCycle = true;
        _pollNext = last;
    }

    protected void PreparePush(byte value, bool last = false) => PrepareWrite((ushort)(0x0100 | S--), value, last);

    protected void PreparePull(bool last = false) => PrepareRead((ushort)(0x0100 | ++S), last);

    // A read of the stack that does not move S.
    protected void PrepareStackDummy() => PrepareRead((ushort)(0x0100 | S));

    // Ends the instruction: the coming cycle fetches an opcode.
    protected void Finish()
    {
        Enter(Stage.Fetch);
        IsWriteCycle = false;
        _pollNext = false;
    }

    // Ends the instruction and continues at the given address.
    protected void FinishAt(ushort address)
    {
        PC = address;
        Finish();
    }

    // Call after the cycle that read a branch's offset. Ends the branch or begins the jump.
    // - taken, Whether to branch.
    // - rereadsPC, If a page is crossed, the extra cycle reads PC again, not the uncorrected target.
    protected void BeginBranch(bool taken, bool rereadsPC = false)
    {
        if (!taken)
        {
            Finish();
            return;
        }
        _branchTarget = (ushort)(PC + (sbyte)DataBus);
        _branchRereadsPC = rereadsPC;
        Enter(Stage.Branch);
        PrepareRead(PC, last: BranchPollsInThirdCycle);
    }

    // Stops the processor. It reads the given address until it is reset.
    protected void Halt(ushort address)
    {
        Enter(Stage.Halted);
        PrepareRead(address);
    }

    // Waits one more cycle, or finishes if an interrupt line is active, whatever I says.
    protected void WaitForInterrupt()
    {
        Waiting = !(_nmiPending || IrqLine);
        if (Waiting)
        {
            PrepareRead(PC);
            return;
        }
        PollInterrupts();
        Finish();
    }

    // One step of a push instruction.
    protected void StepPush(byte value)
    {
        switch (_step)
        {
            case 1: PrepareRead(PC); break;
            case 2: PreparePush(value, last: true); break;
            default: Finish(); break;
        }
    }

    // One step of a pull instruction. True when the value has arrived in DataBus.
    protected bool StepPull()
    {
        switch (_step)
        {
            case 1: PrepareRead(PC); return false;
            case 2: PrepareStackDummy(); return false;
            case 3: PreparePull(last: true); return false;
            default: Finish(); return true;
        }
    }

    // Scratch byte for sequences, typically the low byte of an address.
    protected byte Latch { get; set; }

    // The address made of the byte just read (high) and Latch (low).
    protected ushort LatchedAddress => (ushort)(DataBus << 8 | Latch);

    // High byte of the last indexed instruction's address before indexing.
    protected byte BaseHigh { get; private set; }

    // ---- The sequencer --------------------------------------------------------

    private void Enter(Stage stage, int step = 0)
    {
        _stage = stage;
        _step = step;
    }

    private void PollInterrupts() => _interruptDue |= _nmiPending || (IrqLine && !I);

    private void FinishFetch()
    {
        if (_interruptDue)
        {
            // The opcode is thrown away and PC stays where it is.
            _interruptDue = false;
            Enter(Stage.Interrupt, step: 1);
            StepInterrupt(hardware: true);
            return;
        }

        InstructionAddress = PC++;
        Opcode = DataBus;
        _instruction = _instructions[Opcode];
        Enter(Stage.Address, step: 1);
        StepAddress();
    }

    private void StepAddress()
    {
        Operation operation = _instruction.Operation;
        AddressingMode mode = _instruction.Mode;

        // Modes with an address or offset all read its first byte in their second cycle.
        if (_step == 1 && mode is not (Implied or Accumulator or Immediate or Special))
        {
            PrepareFetch(last: mode == Relative);
            return;
        }

        switch (mode)
        {
            case Implied:
            case Accumulator:
                if (_step == 1)
                {
                    PrepareRead(PC, last: true);
                    break;
                }
                if (mode == Accumulator) A = Modify(operation, A);
                else ExecuteImplied(operation);
                Finish();
                break;

            case Immediate:
                BeginOperand(PC);
                _advancePC = true;
                break;

            case ZeroPage:
                BeginOperand(DataBus);
                break;

            case ZeroPageX:
            case ZeroPageY:
                if (_step == 2)
                {
                    Latch = DataBus;
                    PrepareRead(Latch);
                    break;
                }
                BeginOperand((byte)(Latch + (mode == ZeroPageX ? X : Y))); // wraps in page zero
                break;

            case Absolute:
            case AbsoluteX:
            case AbsoluteY:
                if (_step == 2)
                {
                    Latch = DataBus;
                    PrepareFetch();
                }
                else if (mode == Absolute) BeginOperand(LatchedAddress);
                else if (_step == 3) Index(LatchedAddress, mode == AbsoluteX ? X : Y);
                else BeginOperand(_effectiveAddress);
                break;

            case IndirectX:
                switch (_step)
                {
                    case 2: Latch = DataBus; PrepareRead(Latch); break;
                    case 3: Latch += X; PrepareRead(Latch); break;
                    case 4: PrepareRead((byte)(Latch + 1)); Latch = DataBus; break;
                    default: BeginOperand(LatchedAddress); break;
                }
                break;

            case IndirectY:
            case ZeroPageIndirect:
                switch (_step)
                {
                    case 2: Latch = DataBus; PrepareRead(Latch); break;
                    case 3: PrepareRead((byte)(Latch + 1)); Latch = DataBus; break;
                    case 4 when mode == IndirectY: Index(LatchedAddress, Y); break;
                    case 4: BeginOperand(LatchedAddress); break;
                    default: BeginOperand(_effectiveAddress); break;
                }
                break;

            case Relative:
                BeginBranch(BranchTaken(operation));
                break;

            case Special:
                StepCommonSpecial(operation);
                break;
        }
    }

    private void Index(ushort baseAddress, byte index)
    {
        BaseHigh = (byte)(baseAddress >> 8);
        _effectiveAddress = (ushort)(baseAddress + index);
        ushort unfixed = (ushort)(baseAddress & 0xFF00 | _effectiveAddress & 0x00FF);

        if (NeedsFixupCycle(_instruction, pageCrossed: unfixed != _effectiveAddress))
            PrepareRead(FixupAddress(unfixed));
        else
            BeginOperand(_effectiveAddress);
    }

    private bool NeedsDecimalCycle =>
        DecimalTakesExtraCycle && D && _instruction.Operation is ADC or SBC;

    private void BeginOperand(ushort address)
    {
        Enter(Stage.Operand);
        switch (_instruction.Access)
        {
            case MemoryAccess.Read:
                _decimalCycleDone = !NeedsDecimalCycle;
                PrepareRead(address, last: _decimalCycleDone);
                break;
            case MemoryAccess.Write:
                byte value = ValueToStore(_instruction.Operation, ref address);
                PrepareWrite(address, value, last: true);
                break;
            case MemoryAccess.Modify:
                PrepareRead(address);
                break;
        }
        _effectiveAddress = address;
    }

    private void StepOperand()
    {
        switch (_instruction.Access)
        {
            case MemoryAccess.Read:
                if (_step == 1) _operand = DataBus;
                if (!_decimalCycleDone)
                {
                    _decimalCycleDone = true;
                    PrepareRead(DecimalCycleAddress(_effectiveAddress), last: true);
                    break;
                }
                ExecuteRead(_instruction.Operation, _operand);
                Finish();
                break;

            case MemoryAccess.Write:
                Finish();
                break;

            case MemoryAccess.Modify:
                switch (_step)
                {
                    case 1:
                        _operand = DataBus;
                        if (ModifyWritesTwice) PrepareWrite(_effectiveAddress, _operand);
                        else PrepareRead(_effectiveAddress);
                        break;
                    case 2:
                        PrepareWrite(_effectiveAddress, Modify(_instruction.Operation, _operand), last: true);
                        break;
                    default:
                        Finish();
                        break;
                }
                break;
        }
    }

    private void StepBranch()
    {
        ushort unfixed = (ushort)(PC & 0xFF00 | _branchTarget & 0x00FF);
        if (_step == 1 && unfixed != _branchTarget)
            PrepareRead(_branchRereadsPC ? PC : unfixed, last: true);
        else
            FinishAt(_branchTarget);
    }

    private void StepCommonSpecial(Operation operation)
    {
        switch (operation)
        {
            case PHA: StepPush(A); break;
            case PHP: StepPush(P); break; // B is pushed as 1
            case PLA: if (StepPull()) A = SetNZ(DataBus); break;
            case PLP: if (StepPull()) P = DataBus; break;

            case BRK: StepInterrupt(hardware: false); break;

            case JMP when Opcode == 0x4C:
                switch (_step)
                {
                    case 1: PrepareFetch(); break;
                    case 2: Latch = DataBus; PrepareFetch(last: true); break;
                    default: FinishAt(LatchedAddress); break;
                }
                break;

            case JSR:
                switch (_step)
                {
                    case 1: PrepareFetch(); break;
                    case 2: Latch = DataBus; PrepareStackDummy(); break;
                    case 3: PreparePush((byte)(PC >> 8)); break;
                    case 4: PreparePush((byte)PC); break;
                    case 5: PrepareRead(PC, last: true); break;
                    default: FinishAt(LatchedAddress); break;
                }
                break;

            case RTS:
                switch (_step)
                {
                    case 1: PrepareRead(PC); break;
                    case 2: PrepareStackDummy(); break;
                    case 3: PreparePull(); break;
                    case 4: Latch = DataBus; PreparePull(); break;
                    case 5: PC = LatchedAddress; PrepareRead(PC, last: true); break;
                    default: FinishAt((ushort)(PC + 1)); break;
                }
                break;

            case RTI:
                switch (_step)
                {
                    case 1: PrepareRead(PC); break;
                    case 2: PrepareStackDummy(); break;
                    case 3: PreparePull(); break;
                    case 4: P = DataBus; PreparePull(); break;
                    case 5: Latch = DataBus; PreparePull(last: true); break;
                    default: FinishAt(LatchedAddress); break;
                }
                break;

            default: StepSpecial(operation, _step); break;
        }
    }

    // BRK, IRQ and NMI share this sequence. It never samples the interrupt lines, so the
    // handler's first instruction always runs before another interrupt is taken.
    private void StepInterrupt(bool hardware)
    {
        switch (_step)
        {
            case 1: PrepareRead(PC); _advancePC = !hardware; break; // BRK skips a padding byte
            case 2: PreparePush((byte)(PC >> 8)); break;
            case 3: PreparePush((byte)PC); break;
            case 4: PreparePush(hardware ? (byte)(P & ~BreakFlag) : P); break;
            case 5:
                // The vector is chosen only now, so a late NMI can take over.
                bool nmi = _nmiPending && (hardware || NmiCanHijackBrk);
                if (nmi) _nmiPending = false;
                SetInterruptFlags();
                PrepareRead(nmi ? NmiVector : IrqVector);
                break;
            case 6: Latch = DataBus; PrepareRead((ushort)(_nextAddress + 1)); break;
            default: FinishAt(LatchedAddress); break;
        }
    }

    private void StepReset()
    {
        switch (_step)
        {
            case 1: PrepareRead(PC); break;
            case 2:
            case 3:
            case 4: PrepareRead((ushort)(0x0100 | S--)); break; // pushes, with writing disabled
            case 5: SetInterruptFlags(); PrepareRead(ResetVector); break;
            case 6: Latch = DataBus; PrepareRead(ResetVector + 1); break;
            default: FinishAt(LatchedAddress); break;
        }
    }

    private void SetInterruptFlags()
    {
        I = true;
        if (InterruptsClearDecimal) D = false;
    }

    // ---- Operations -------------------------------------------------------------

    protected byte SetNZ(byte value)
    {
        Z = value == 0;
        N = (value & 0x80) != 0;
        return value;
    }

    private bool BranchTaken(Operation operation) => operation switch
    {
        BPL => !N,
        BMI => N,
        BVC => !V,
        BVS => V,
        BCC => !C,
        BCS => C,
        BNE => !Z,
        BEQ => Z,
        BRA => true,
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
            default: throw Unhandled(operation);
        }
    }

    // Carries out an instruction that read "value"
    protected virtual void ExecuteRead(Operation operation, byte value)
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
            default: throw Unhandled(operation);
        }
    }

    // The new value for a read-modify-write instruction.
    protected virtual byte Modify(Operation operation, byte value) => operation switch
    {
        ASL => SetNZ(ShiftLeft(value, carryIn: false)),
        ROL => SetNZ(ShiftLeft(value, carryIn: C)),
        LSR => SetNZ(ShiftRight(value, carryIn: false)),
        ROR => SetNZ(ShiftRight(value, carryIn: C)),
        INC => SetNZ((byte)(value + 1)),
        DEC => SetNZ((byte)(value - 1)),
        _ => throw Unhandled(operation),
    };

    // The value a store instruction writes. It may still change the address.
    protected virtual byte ValueToStore(Operation operation, ref ushort address) => operation switch
    {
        STA => A,
        STX => X,
        STY => Y,
        _ => throw Unhandled(operation),
    };

    protected byte ShiftLeft(byte value, bool carryIn)
    {
        C = (value & 0x80) != 0;
        return (byte)(value << 1 | (carryIn ? 0x01 : 0));
    }

    protected byte ShiftRight(byte value, bool carryIn)
    {
        C = (value & 0x01) != 0;
        return (byte)(value >> 1 | (carryIn ? 0x80 : 0));
    }

    protected void Compare(byte register, byte value)
    {
        C = register >= value;
        SetNZ((byte)(register - value));
    }

    protected void Add(byte value)
    {
        if (D && HasDecimalMode) AddDecimal(value);
        else AddBinary(value);
    }

    protected void Subtract(byte value)
    {
        if (D && HasDecimalMode) SubtractDecimal(value);
        else SubtractBinary(value);
    }

    protected void AddBinary(byte value)
    {
        int sum = A + value + (C ? 1 : 0);
        V = (~(A ^ value) & (A ^ sum) & 0x80) != 0;
        C = sum > 0xFF;
        A = SetNZ((byte)sum);
    }

    protected void SubtractBinary(byte value) => AddBinary((byte)~value);

    protected static InvalidOperationException Unhandled(Operation operation) =>
        new($"The opcode table has {operation} where this processor cannot run it.");

    // ---- The opcode table ---------------------------------------------------------

    // A new table with the 151 documented opcodes. The caller must fill in the others.
    protected static Instruction[] CreateDocumentedInstructions()
    {
        var t = new Instruction[256];

        // The eight accumulator instructions and their eight modes form a regular block.
        Operation[] accumulator = [ORA, AND, EOR, ADC, STA, LDA, CMP, SBC];
        for (int i = 0; i < 8; i++)
        {
            int row = i << 5;
            t[row | 0x01] = new(accumulator[i], IndirectX);
            t[row | 0x05] = new(accumulator[i], ZeroPage);
            if (accumulator[i] != STA) t[row | 0x09] = new(accumulator[i], Immediate);
            t[row | 0x0D] = new(accumulator[i], Absolute);
            t[row | 0x11] = new(accumulator[i], IndirectY);
            t[row | 0x15] = new(accumulator[i], ZeroPageX);
            t[row | 0x19] = new(accumulator[i], AbsoluteY);
            t[row | 0x1D] = new(accumulator[i], AbsoluteX);
        }

        (int Row, Operation Operation)[] modify =
            [(0x00, ASL), (0x20, ROL), (0x40, LSR), (0x60, ROR), (0xC0, DEC), (0xE0, INC)];
        foreach (var (row, operation) in modify)
        {
            t[row | 0x06] = new(operation, ZeroPage);
            t[row | 0x0E] = new(operation, Absolute);
            t[row | 0x16] = new(operation, ZeroPageX);
            t[row | 0x1E] = new(operation, AbsoluteX);
            if (row < 0x80) t[row | 0x0A] = new(operation, Accumulator);
        }

        Operation[] branches = [BPL, BMI, BVC, BVS, BCC, BCS, BNE, BEQ];
        for (int i = 0; i < 8; i++) t[i << 5 | 0x10] = new(branches[i], Relative);

        t[0x24] = new(BIT, ZeroPage);
        t[0x2C] = new(BIT, Absolute);

        t[0x84] = new(STY, ZeroPage);
        t[0x8C] = new(STY, Absolute);
        t[0x94] = new(STY, ZeroPageX);
        t[0x86] = new(STX, ZeroPage);
        t[0x8E] = new(STX, Absolute);
        t[0x96] = new(STX, ZeroPageY);

        t[0xA0] = new(LDY, Immediate);
        t[0xA4] = new(LDY, ZeroPage);
        t[0xAC] = new(LDY, Absolute);
        t[0xB4] = new(LDY, ZeroPageX);
        t[0xBC] = new(LDY, AbsoluteX);
        t[0xA2] = new(LDX, Immediate);
        t[0xA6] = new(LDX, ZeroPage);
        t[0xAE] = new(LDX, Absolute);
        t[0xB6] = new(LDX, ZeroPageY);
        t[0xBE] = new(LDX, AbsoluteY);

        t[0xC0] = new(CPY, Immediate);
        t[0xC4] = new(CPY, ZeroPage);
        t[0xCC] = new(CPY, Absolute);
        t[0xE0] = new(CPX, Immediate);
        t[0xE4] = new(CPX, ZeroPage);
        t[0xEC] = new(CPX, Absolute);

        t[0x00] = new(BRK, Special);
        t[0x20] = new(JSR, Special);
        t[0x40] = new(RTI, Special);
        t[0x60] = new(RTS, Special);
        t[0x4C] = new(JMP, Special);
        t[0x6C] = new(JMP, Special);
        t[0x08] = new(PHP, Special);
        t[0x28] = new(PLP, Special);
        t[0x48] = new(PHA, Special);
        t[0x68] = new(PLA, Special);

        t[0x18] = new(CLC, Implied);
        t[0x38] = new(SEC, Implied);
        t[0x58] = new(CLI, Implied);
        t[0x78] = new(SEI, Implied);
        t[0xB8] = new(CLV, Implied);
        t[0xD8] = new(CLD, Implied);
        t[0xF8] = new(SED, Implied);
        t[0x88] = new(DEY, Implied);
        t[0x8A] = new(TXA, Implied);
        t[0x98] = new(TYA, Implied);
        t[0x9A] = new(TXS, Implied);
        t[0xA8] = new(TAY, Implied);
        t[0xAA] = new(TAX, Implied);
        t[0xBA] = new(TSX, Implied);
        t[0xC8] = new(INY, Implied);
        t[0xCA] = new(DEX, Implied);
        t[0xE8] = new(INX, Implied);
        t[0xEA] = new(NOP, Implied);
        return t;
    }
}
