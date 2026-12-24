namespace Minh6502;

// All the pins of the CPU. The machine sets the inputs; the CPU drives the outputs.
//
//   Pin          Direction  Here
//   A0-A15       out        Address
//   D0-D7        in/out     Data
//   R/W          out        IsWrite
//   IRQ          in         IrqLine
//   NMI          in         NmiLine
//   RDY          in         Ready
//   RES          in         Reset()
//   clock in     in         Cpu.Tick()
//   clock out    out        TickBus()
//
// The SO and SYNC pins are not emulated.
public class Pins(IBus bus)
{
    // ---- Outputs, and the data pins: connected to the bus ----

    public ushort Address
    {
        get => bus.Address;
        internal set => bus.Address = value;
    }

    public byte Data
    {
        get => bus.Data;
        internal set => bus.Data = value;
    }

    public bool IsWrite
    {
        get => bus.IsWrite;
        internal set => bus.IsWrite = value;
    }

    // Lets the bus carry out the access that the other pins describe.
    internal void TickBus() => bus.Tick();

    // ---- Inputs ----

    // The IRQ input, true = asserted (the pin is low). Level triggered.
    public bool IrqLine { get; set; }

    // The NMI input, true = asserted (the pin is low). Triggers when it becomes asserted.
    public bool NmiLine
    {
        get;
        set
        {
            if (value && !field) NmiPending = true;
            field = value;
        }
    }

    // The RDY input. While it is false the processor repeats its current read cycle. Write
    // cycles still complete.
    public bool Ready { get; set; } = true;

    // The RES input, as a pulse. The next cycle begins the 7-cycle reset sequence, abandoning
    // whatever was in progress.
    public void Reset()
    {
        NmiPending = false;
        ResetPending = true;
    }

    // ---- Latches behind the inputs, cleared by the CPU when it responds ----

    internal bool NmiPending { get; set; }

    internal bool ResetPending { get; set; }
}
