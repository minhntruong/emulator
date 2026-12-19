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
    public DmcDma DmcDma { get; }

    public bool NmiLine { get; set; }
    public bool IrqLine { get; set; }
    public bool ReadyLine { get; set; } = true;
    public bool ResetLine { get; set; }

    private long _masterTicks;
    private long _cpuCycles;   // every CPU cycle, DMA included: odd and even are put and get cycles
    private bool _hasSteppedOnce;

    public Machine()
    {
        DmcDma = new DmcDma(Apu);
        Bus = new Bus(Ppu, Apu, OamDma);
        Cpu = new Ricoh2A03(Bus);
    }

    /// <summary>Starts the CPU's reset: its next 7 cycles load PC from $FFFC/$FFFD.</summary>
    public void Reset()
    {
        OamDma.Reset();
        DmcDma.Reset();
        Apu.Reset();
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

        // Which of "get" and "put" comes first after power-on is not known in real hardware
        // here we just consider cycles on even counts are "get" cycles.
        bool getCycle = (_cpuCycles++ & 1) == 0;

        // The DMC DMA goes first: its get takes priority over an OAM DMA get, which then waits.
        bool oamActive = OamDma.Active;
        bool dmcUsedBus = DmcDma.Tick(Cpu.IsWriteCycle, getCycle, Bus);
        bool oamUsedBus = oamActive && !dmcUsedBus && OamDma.Tick(Cpu.IsWriteCycle, getCycle, Bus);

        // DMA holds RDY low. Held, the CPU repeats its reads, but writes still complete.
        Cpu.Ready = ReadyLine && !oamActive && !DmcDma.HoldsCpu;

        // Tick the CPU unless a DMA used the bus this cycle
        if (!dmcUsedBus && !oamUsedBus)
            Cpu.Tick();

        Apu.TickCpuCycle();
    }
}