namespace Cpu6502.Arlet;

/// <summary>
/// The core with a 64 KB memory around it. The core wants a synchronous memory (as the
/// README says: "valid data (DI) is expected on the cycle after valid address"), like a
/// block RAM: at each edge the memory takes the address and writes the byte of a write,
/// and the byte it read is shown after the edge.
///
/// One call to <see cref="Tick"/> is one clock, and one CPU cycle. There is no timer:
/// the core takes a new bus cycle at every clock, so it runs at the clock speed.
/// </summary>
public sealed class ArletComputer
{
    public byte[] Memory { get; } = new byte[65536];
    public ArletCpu Cpu { get; }

    /// <param name="decimalMode">false for a NES style CPU without BCD arithmetic (see <see cref="ArletCpu"/>)</param>
    /// <param name="nmosJmpIndirectBug">true for the page-wrap of JMP ($xxFF) of the NMOS 6502 (see <see cref="ArletCpu"/>)</param>
    public ArletComputer(bool decimalMode = true, bool nmosJmpIndirectBug = false) =>
        Cpu = new ArletCpu(decimalMode, nmosJmpIndirectBug);

    public bool Irq { get; set; }
    public bool Nmi { get; set; }
    public bool Rdy { get; set; } = true;

    private byte _di;     // the output register of the memory: DI, in the next cycle

    /// <summary>Total clock edges so far.</summary>
    public long Cycles { get; private set; }

    public void Load(ushort address, byte[] bytes)
    {
        Array.Copy(bytes, 0, Memory, address, bytes.Length);
    }

    /// <summary>One rising edge of the clock.</summary>
    public void Tick(bool reset = false)
    {
        // the core works out its bus from its registers and the DI of now...
        Cpu.Tick(_di, Irq, Nmi, Rdy, reset);

        // ...and the memory takes that bus at the same edge. Read first: a write
        // cycle does not show the byte it writes.
        _di = Memory[Cpu.AB];
        if (Cpu.WE)
            Memory[Cpu.AB] = Cpu.DO;

        Cycles++;
    }

    /// <summary>Hold reset for a few clocks, then let go. The core starts from the vector at $FFFC.</summary>
    public void Reset(int clocks = 8)
    {
        for (int i = 0; i < clocks; i++)
            Tick(reset: true);
    }
}
