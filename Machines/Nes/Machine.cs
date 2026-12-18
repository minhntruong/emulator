using Claude6502;

namespace Nes;

public sealed partial class Machine
{
    public Clock Clock { get; } = new();
    public Bus Bus { get; }
    public Ricoh2A03 Cpu { get; }
    public Ppu Ppu { get; } = new();
    public Apu Apu { get; } = new();
    public OamDma OamDma { get; } = new();

    public bool NmiLine { get; set; }
    public bool IrqLine { get; set; }
    public bool ReadyLine { get; set; } = true;
    public bool ResetLine { get; set; }

    private long _masterTicks;
    private long _cpuCycles;   // every CPU cycle, DMA included: odd and even are put and get cycles
    private bool _hasSteppedOnce;

    public Machine()
    {
        Bus = new Bus(Ppu, OamDma);
        Cpu = new Ricoh2A03(Bus);
    }

    /// <summary>Starts the CPU's reset: its next 7 cycles load PC from $FFFC/$FFFD.</summary>
    public void Reset()
    {
        OamDma.Reset();
        Cpu.Reset();
    }

    public void Tick(double elapsedSeconds)
    {
        Clock.Advance(elapsedSeconds);

        if (HandleStep())
            return;

        while (Clock.HasCpuCycleBudget())
        {
            ExecuteCpuCycleCore();
            Clock.ConsumeMasterTicks(Clock.CpuDivisor);
            _hasSteppedOnce = true;
        }
    }

    private void ExecuteCpuCycleCore()
    {
        // 12 master ticks = 3 PPU dots (each dot is 4 master ticks) + 1 CPU cycle
        for (int i = 0; i < Clock.CpuDivisor / Clock.PpuDivisor; i++)
        {
            Ppu.TickDot();
        }

        _masterTicks += Clock.CpuDivisor;
        ClockCpuCycle();
    }

    private void ClockCpuCycle()
    {
        // RESET held: the reset sequence starts again every cycle
        if (ResetLine)
            Cpu.Reset();

        Cpu.NmiLine = NmiLine || Ppu.NmiAsserted;   // the CPU remembers the edge
        Cpu.IrqLine = IrqLine || Apu.IrqPending;
        // DMA holds RDY low. Held, the CPU repeats its reads, but writes still complete.
        Cpu.Ready = ReadyLine && !OamDma.Active;

        // Which of get and put comes first after power-on is not known; here even cycles are get cycles.
        bool getCycle = (_cpuCycles++ & 1) == 0;

        // In a DMA transfer cycle the bus is the DMA's, and the halted CPU is not clocked
        if (!OamDma.Active || !OamDma.Clock(Cpu.IsWriteCycle, getCycle, Bus))
            Cpu.Tick();                            // reads or writes through Bus

        Apu.TickCpuCycle();
    }
}