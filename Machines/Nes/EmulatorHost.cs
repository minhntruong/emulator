using System.Diagnostics;
using System.Threading;

namespace Nes;

public sealed class EmulatorHost : IDisposable
{
    public Machine Machine { get; }

    private readonly object _lock = new();
    private volatile bool _running;
    private Thread? _thread;

    private bool? _pendingPaused;
    private double? _pendingTargetMasterHz;
    private StepMode? _pendingStep;

    public EmulatorHost(Machine machine)
    {
        Machine = machine ?? throw new ArgumentNullException(nameof(machine));
    }

    public void Start()
    {
        if (_running)
            return;

        _running = true;
        _thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "EmulatorHostThread"
        };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join();
        _thread = null;
    }

    public void SetPaused(bool paused)
    {
        lock (_lock)
        {
            _pendingPaused = paused;
        }
    }

    public void SetTargetMasterHz(double masterHz)
    {
        lock (_lock)
        {
            _pendingTargetMasterHz = Math.Max(0.1, masterHz);
        }
    }

    // Sets speed by target CPU clock rate (e.g., 3.0 for 3 Hz, 1_000_000.0 for 1 MHz)
    public void SetTargetCpuHz(double cpuHz)
    {
        SetTargetMasterHz(Math.Max(0.1, cpuHz) * Clock.CpuDivisor);
    }

    // Set to full 21.477272 MHz NTSC master clock
    public void SetFullNtscSpeed()
    {
        SetTargetMasterHz(Clock.MasterClockHz);
    }

    public void RequestSingleInstruction() => QueueStep(StepMode.SingleInstruction);

    public void RequestSingleCpuCycle() => QueueStep(StepMode.SingleCpuCycle);

    public void RequestSinglePpuDot() => QueueStep(StepMode.SinglePpuDot);

    public void RequestSingleScanline() => QueueStep(StepMode.SingleScanline);

    public void RequestSingleFrame() => QueueStep(StepMode.SingleFrame);

    private void QueueStep(StepMode mode)
    {
        lock (_lock)
        {
            _pendingPaused = true;
            _pendingStep = mode;
        }
    }

    private void ApplyPendingCommands()
    {
        bool? paused;
        double? targetMasterHz;
        StepMode? step;

        lock (_lock)
        {
            paused = _pendingPaused;
            targetMasterHz = _pendingTargetMasterHz;
            step = _pendingStep;

            _pendingPaused = null;
            _pendingTargetMasterHz = null;
            _pendingStep = null;
        }

        if (targetMasterHz.HasValue)
            Machine.Clock.TargetMasterHz = targetMasterHz.Value;

        if (paused.HasValue)
            Machine.Clock.IsPaused = paused.Value;

        if (step.HasValue)
        {
            switch (step.Value)
            {
                case StepMode.SingleInstruction:
                    Machine.Clock.StepInstruction();
                    break;
                case StepMode.SingleCpuCycle:
                    Machine.Clock.StepCpuCycle();
                    break;
                case StepMode.SinglePpuDot:
                    Machine.Clock.StepPpuDot();
                    break;
                case StepMode.SingleScanline:
                    Machine.Clock.StepScanline();
                    break;
                case StepMode.SingleFrame:
                    Machine.Clock.StepFrame();
                    break;
            }
        }
    }

    private void RunLoop()
    {
        long previousTimestamp = Stopwatch.GetTimestamp();

        while (_running)
        {
            ApplyPendingCommands();

            long now = Stopwatch.GetTimestamp();
            double elapsedSeconds = (now - previousTimestamp) / (double)Stopwatch.Frequency;
            previousTimestamp = now;

            Machine.Tick(elapsedSeconds);

            // Yield briefly when paused or when less than a full CPU cycle (12 master ticks) is ready
            if (Machine.Clock.IsPaused || !Machine.Clock.HasCpuCycleBudget())
            {
                Thread.Sleep(1);
            }
        }
    }

    public void Dispose() => Stop();
}