using System;

namespace BenEater_01;

/// <summary>
/// Ben's clock module: it drives the 6502's clock pin directly, so one pulse is one CPU cycle.
/// Running, it turns the time that passed into a budget of whole cycles; paused, it gives single steps.
/// </summary>
public sealed class Clock
{
    /// <summary>
    /// The longest gap it makes up for: after a stall (a breakpoint, a dragged window) it does not race to catch up.
    /// It is also the only limit on the budget. The caller spends the whole budget each pass, so a pass is
    /// never asked for more than this much time's worth of cycles. When the CPU can't keep up, the clock
    /// runs as fast as the CPU can instead of piling up a backlog.
    /// It must be longer than one pass of the main loop (10 ms of sleep, often 15-30 ms on Windows), or time is lost every pass.
    /// </summary>
    private const double MaxElapsedSeconds = 0.05;

    // Target CPU Hz (e.g., 3.0 for 3 Hz, 1_000_000.0 for 1 MHz)
    public double TargetCpuHz { get; set; } = 1_000_000.0;
    public bool IsPaused { get; set; }

    /// <summary>CPU cycles owed for the time that passed; may hold a fraction of a cycle.</summary>
    public double CycleBudget { get; private set; }

    private StepMode _pendingStep = StepMode.None;

    public void StepInstruction() => _pendingStep = StepMode.Instruction;
    public void StepCpuCycle() => _pendingStep = StepMode.CpuCycle;

    public void Advance(double elapsedSeconds)
    {
        if (_pendingStep != StepMode.None)
            return;

        if (IsPaused)
        {
            CycleBudget = 0;
            return;
        }

        CycleBudget += Math.Min(elapsedSeconds, MaxElapsedSeconds) * TargetCpuHz;
    }

    public StepMode ConsumeStep()
    {
        var step = _pendingStep;
        _pendingStep = StepMode.None;
        return step;
    }

    public void ConsumeCycle() => CycleBudget -= 1;
}
