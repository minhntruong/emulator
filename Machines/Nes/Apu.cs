using System;

namespace Nes;

public sealed class Apu
{
    public bool IrqPending { get; set; }

    public void TickCpuCycle()
    {
        // Advance tone/envelope/length/frame counters and DMC
    }
}