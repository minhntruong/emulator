using Minh6502_00;
using Minh6502_Core;

namespace Minh_01;

// The CPU and its clock. There is nothing else: the CPU's data pins are wired to NOP.
public sealed class Computer
{
    // Power-on: the CPU begins with its reset sequence
    public Computer(ICpu cpu)
    {
        Cpu = cpu;
        Cpu.Reset();
    }

    public Clock Clock { get; } = new();

    public ICpu Cpu { get; }

    public long Cycles { get; private set; }

    public void Tick()
    {
        Cpu.Tick();
        Cycles++;
    }

    // Runs the cycles that are due after this much time, or the single step that was asked for.
    public void Tick(double elapsedSeconds)
    {
        Clock.Advance(elapsedSeconds);

        if (Clock.ConsumeStep())
        {
            Tick();
            return;
        }

        while (Clock.CycleBudget >= 1)
        {
            Tick();
            Clock.ConsumeCycle();
        }
    }
}
