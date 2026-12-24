using static Minh6502.State;

namespace Minh6502;

// An NMOS 6502 with a call tree that is deep instead of wide: no method contains more than
// three method calls. Choices between many cases are therefore made in steps of at most three.
//
// - Pins.cs            all the pins, in a class of their own
// - Cpu.cs             registers and the clock cycle
// - Cpu.Pins.cs        how the CPU uses its pins
// - Cpu.Next.cs        which state follows, for instructions that work on data
// - Cpu.Flow.cs        which state follows, for branches, jumps, the stack and interrupts
// - Cpu.Operations.cs  what the instructions compute
public partial class Cpu(IBus bus)
{
    public const ushort NmiVector = 0xFFFA;
    public const ushort ResetVector = 0xFFFC;
    public const ushort IrqVector = 0xFFFE;

    public Pins Pins { get; } = new(bus);

    // ---- Registers ----

    public byte A { get; set; }
    public byte X { get; set; }
    public byte Y { get; set; }
    public byte S { get; set; }

    // Set PC only between instructions.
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

    // ---- Execution state ----

    // The state of the coming cycle.
    public State State { get; private set; } = Fetch;

    public long Cycles { get; private set; }

    public bool AtInstructionBoundary => State is Fetch or InterruptFetch;

    // ---- Internal latches ----

    private Instruction _instruction;
    private byte _input;         // the byte read in this cycle
    private byte _data;          // a byte kept for a later cycle
    private ushort _address;     // effective address, or the pointer to it, as far as it is known
    private byte _baseHigh;      // high byte of the address before indexing
    private bool _pageCrossed;   // indexing carried out of the low byte
    private bool _held;          // RDY stops this cycle
    private bool _interruptDue;  // the outcome of sampling the interrupt lines

    // The 16-bit value whose low byte came in an earlier cycle and whose high byte came in this one.
    private ushort InputWord => (ushort)(_input << 8 | _data);

    // ---- Running ----

    // Runs one clock cycle, which is one bus access.
    public void Tick()
    {
        BeginCycle();
        Pins.TickBus();
        EndCycle();
    }

    // Runs to the next instruction boundary: one instruction, interrupt sequence or reset. It
    // returns early when the processor is held by RDY or jammed. Returns the number of cycles used.
    public int Step()
    {
        int cycles = 0;
        do
        {
            Tick();
            cycles++;
        }
        while (!AtInstructionBoundary && Pins.Ready && State != Jammed);
        return cycles;
    }

    // Everything is decided before the bus access, so from the inputs as the previous cycle left them.
    private void BeginCycle()
    {
        Cycles++;
        TakeReset();
        SampleInterrupts();
        DrivePins();

        // The CPU can be held on the Ready flag, except when the bus is writing
        _held = Pins.Ready == false && Pins.IsWrite == false;
    }

    private void EndCycle()
    {
        if (_held) return;
        _input = Pins.Data;
        State = Next();
    }
}
