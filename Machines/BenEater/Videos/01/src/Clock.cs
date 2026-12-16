using System;

namespace BenEater_01;

public sealed class Clock
{
    // Target CPU Hz (e.g., 3.0 for 3 Hz, 1_000_000.0 for 1 MHz, 1_789_773.0 for NTSC)
    public double TargetCpuHz { get; set; } = 1_000_000.0;
    public bool IsPaused { get; set; }
    public double MasterTickBudget { get; private set; }

    private StepMode _pendingStep = StepMode.None;

    public void StepInstruction() => _pendingStep = StepMode.Instruction;
    public void StepCpuCycle() => _pendingStep = StepMode.CpuCycle;
    public void StepMasterTick() => _pendingStep = StepMode.MasterTick;

    public void Advance(double elapsedSeconds)
    {
        if (_pendingStep != StepMode.None)
            return;

        if (IsPaused)
        {
            MasterTickBudget = 0;
            return;
        }

        double clampedDt = Math.Min(elapsedSeconds, 0.05);
        double masterTicksPerSec = clampedDt * TargetCpuHz * 12.0;
        MasterTickBudget += masterTicksPerSec;

        double maxBudget = Math.Max(12.0 * 16.0, TargetCpuHz * 12.0 * 0.01);
        if (MasterTickBudget > maxBudget)
            MasterTickBudget = maxBudget;
    }

    public StepMode ConsumeStep()
    {
        var step = _pendingStep;
        _pendingStep = StepMode.None;
        return step;
    }

    public void ConsumeMasterTicks(int ticks) => MasterTickBudget -= ticks;
}