namespace BenEater_01;

public class Computer(IProcessor cpu)
{
    public const byte DataInput = 0xEA;
    public Clock Clock { get; } = new();
    public IProcessor Cpu { get; } = cpu;
    public long Cycles { get; private set; }

    public void Tick()
    {
        Cpu.Tick(reset: Cycles == 0);
        Cycles++;
    }

    public void Tick(double elapsedSeconds)
    {
        Clock.Advance(elapsedSeconds);

        switch (Clock.ConsumeStep())
        {
            case StepMode.CpuCycle:
                Tick();
                return;

            case StepMode.Instruction:
                StepOneInstruction();
                return;
        }

        while (Clock.CycleBudget >= 1)
        {
            Tick();
            Clock.ConsumeCycle();
        }
    }

    private void StepOneInstruction()
    {
        do
        {
            Tick();
        } while (!Cpu.IsAtInstructionBoundary);
    }
}
