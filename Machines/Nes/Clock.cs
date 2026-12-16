using System;

namespace Nes;

public enum StepMode
{
    None,
    SingleInstruction,
    SingleCpuCycle,
    SinglePpuDot,
    SingleScanline,
    SingleFrame
}

public sealed class Clock
{
    public const double MasterClockHz = 21_477_272.0;
    public const int PpuDivisor = 4;
    public const int CpuDivisor = 12;

    // Longest gap to catch up on. Must exceed Thread.Sleep(1), which can take ~16 ms on Windows.
    private const double MaxCatchUpSeconds = 0.05;

    // Paced master ticks per real-world second (defaults to full 21.477272 MHz)
    public double TargetMasterHz { get; set; } = MasterClockHz;

    public bool IsPaused { get; set; }

    public double MasterTickBudget { get; private set; }

    private StepMode _pendingStep = StepMode.None;

    public double TargetCpuHz
    {
        get => TargetMasterHz / CpuDivisor;
        set => TargetMasterHz = Math.Max(0.1, value) * CpuDivisor;
    }

    public void StepInstruction() => _pendingStep = StepMode.SingleInstruction;

    public void StepCpuCycle() => _pendingStep = StepMode.SingleCpuCycle;

    public void StepPpuDot() => _pendingStep = StepMode.SinglePpuDot;

    public void StepScanline() => _pendingStep = StepMode.SingleScanline;

    public void StepFrame() => _pendingStep = StepMode.SingleFrame;

    public void CancelStep() => _pendingStep = StepMode.None;

    public void Advance(double elapsedSeconds)
    {
        if (_pendingStep != StepMode.None)
            return;

        if (IsPaused)
        {
            MasterTickBudget = 0;
            return;
        }

        double clampedDt = Math.Min(Math.Max(0.0, elapsedSeconds), MaxCatchUpSeconds);
        MasterTickBudget += clampedDt * TargetMasterHz;

        double maxBudget = Math.Max(CpuDivisor * 16.0, TargetMasterHz * MaxCatchUpSeconds);
        if (MasterTickBudget > maxBudget)
            MasterTickBudget = maxBudget;
    }

    public StepMode ConsumeStep()
    {
        var step = _pendingStep;
        _pendingStep = StepMode.None;
        return step;
    }

    public bool HasCpuCycleBudget() => MasterTickBudget >= CpuDivisor;

    public void ConsumeMasterTicks(int ticks)
    {
        MasterTickBudget -= ticks;
        if (MasterTickBudget < 0.0)
            MasterTickBudget = 0.0;
    }
}