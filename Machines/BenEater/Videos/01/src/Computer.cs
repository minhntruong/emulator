using Arlet.Cpu6502;

namespace BenEater_01;

public class Computer
{
    public const byte DataInput = 0xEA;
    public Clock Clock { get; } = new();
    public Cpu Cpu { get; } = new();
    public long Cycles { get; private set; }

    public void Tick()
    {
        Cpu.Tick(DataInput, irq: false, nmi: false, rdy: true, reset: Cycles == 0);
        Cycles++;
    }

    private int _masterCounter;

    public void Tick(double elapsedSeconds)
    {
        Clock.Advance(elapsedSeconds);

        switch (Clock.ConsumeStep())
        {
            case StepMode.MasterTick:
                StepOneMasterTick();
                return;

            case StepMode.CpuCycle:
                StepOneCpuCycle();
                return;

            case StepMode.Instruction:
                StepOneInstruction();
                return;
        }

        while (Clock.MasterTickBudget >= 12.0)
        {
            StepOneCpuCycle();
            Clock.ConsumeMasterTicks(12);
        }
    }

    private void StepOneMasterTick()
    {
        _masterCounter++;

        if (_masterCounter % 12 == 0)
        {
            Tick();
        }
    }

    private void StepOneCpuCycle()
    {
        // 1 CPU cycle = 12 master ticks
        Tick();
        _masterCounter += 12;
    }

    private void StepOneInstruction()
    {
        do
        {
            StepOneCpuCycle();
        } while (!Cpu.IsAtInstructionBoundary);
    }
}
