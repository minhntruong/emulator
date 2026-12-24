namespace Minh_01;

// Ben's clock module: it drives the CPU's clock pin, so one pulse is one CPU cycle.
// Running, it turns the time that passed into a budget of whole cycles; paused, it gives single steps.
public sealed class Clock
{
    // The longest gap it makes up for: after a stall (a breakpoint, a dragged window) it does not race to
    // catch up. It must be longer than one pass of the main loop (10 ms of sleep, often 15-30 ms on
    // Windows), or time is lost every pass.
    private const double MaxElapsedSeconds = 0.05;

    private bool _stepPending;

    public double TargetHz { get; set; } = 1_000_000.0;

    public bool IsPaused { get; set; }

    // CPU cycles owed for the time that passed; may hold a fraction of a cycle.
    public double CycleBudget { get; private set; }

    public void StepCycle() => _stepPending = true;

    public void Advance(double elapsedSeconds)
    {
        if (_stepPending) return;

        if (IsPaused)
        {
            CycleBudget = 0;
            return;
        }

        CycleBudget += Math.Min(elapsedSeconds, MaxElapsedSeconds) * TargetHz;
    }

    // True if a single step was asked for since the last call.
    public bool ConsumeStep()
    {
        bool step = _stepPending;
        _stepPending = false;
        return step;
    }

    public void ConsumeCycle() => CycleBudget -= 1;
}
