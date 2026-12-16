using Arlet.Cpu6502;
using System;

namespace Nes;

public sealed partial class Machine
{
    public Clock Clock { get; } = new();
    public Bus Bus { get; } = new();
    // The NES's 2A03: an NMOS 6502 without decimal mode
    public Cpu Cpu { get; } = new() { NmosBehavior = true, DecimalEnabled = false };
    public Ppu Ppu { get; } = new();
    public Apu Apu { get; } = new();

    public bool NmiLine { get; set; }
    public bool IrqLine { get; set; }
    public bool ReadyLine { get; set; } = true;
    public bool ResetLine { get; set; }

    private byte _dataIn;   // byte the CPU sees on its next tick (the core expects synchronous memory)
    private long _masterTicks;
    private bool _hasSteppedOnce;

    /// <summary>Pulses RESET for one CPU cycle. The CPU then loads PC from $FFFC/$FFFD over its next 6 cycles.</summary>
    public void Reset()
    {
        ResetLine = true;
        ExecuteCpuCycleCore();
        ResetLine = false;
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
        bool nmi = NmiLine || Ppu.NmiAsserted;
        bool irq = IrqLine || Apu.IrqPending;

        Cpu.Tick(_dataIn, irq, nmi, ReadyLine, ResetLine);

        // While stalled the core holds its state, so there is no bus access and _dataIn is kept.
        if (ReadyLine)
        {
            if (Cpu.WE)
            {
                Bus.Write(Cpu.AB, Cpu.DO);
                _dataIn = Cpu.DO;
            }
            else
            {
                _dataIn = Bus.Read(Cpu.AB);
            }
        }

        Apu.TickCpuCycle();
    }
}