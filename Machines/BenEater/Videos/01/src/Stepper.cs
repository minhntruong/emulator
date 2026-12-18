using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace BenEater_01;

/// <summary>
/// The simulation behind the window: the computer, its clock, and the last few bus cycles.
/// It starts paused, like Ben's clock module in single-step mode.
/// It runs the main loop; what the user sees and presses goes through an <see cref="IStepperView"/>, so nothing
/// here touches the console.
/// </summary>
internal sealed class Stepper
{
    public const double RunHz = 3.0;
    public const int HistoryLength = 10;

    private readonly Queue<string> _history = new();
    private bool _quit;

    public Stepper(Computer computer)
    {
        Computer = computer;
        Computer.Clock.TargetCpuHz = RunHz;
        Computer.Clock.IsPaused = true;
    }

    public Computer Computer { get; }
    public IProcessor Cpu => Computer.Cpu;
    public long Cycles => Computer.Cycles;
    public bool IsPaused => Computer.Clock.IsPaused;
    public bool HasStarted => Computer.Cycles > 0;

    /// <summary>The last <see cref="HistoryLength"/> bus cycles, oldest first.</summary>
    public IReadOnlyCollection<string> History => _history;

    public void Step()
    {
        Computer.Clock.IsPaused = true;
        Computer.Clock.StepCpuCycle();
        Advance(0);   // now, not in the main loop: two quick presses must be two steps
    }

    public void ToggleRun() => Computer.Clock.IsPaused = !Computer.Clock.IsPaused;
    public void Quit() => _quit = true;

    /// <summary>Runs until <see cref="Quit"/>: reads input, lets the clock run for the time that passed, redraws.</summary>
    public void Run(IStepperView view)
    {
        view.Open();
        try
        {
            var time = Stopwatch.StartNew();
            while (!_quit)
            {
                view.PollInput();

                double elapsed = time.Elapsed.TotalSeconds;
                time.Restart();
                Advance(elapsed);

                view.Draw();
                Thread.Sleep(10);
            }
        }
        finally
        {
            view.Close();
        }
    }

    /// <summary>Lets the clock run for this long. At 3 Hz that is never more than one cycle, so none is missed here.</summary>
    public void Advance(double elapsedSeconds)
    {
        long before = Computer.Cycles;
        Computer.Tick(elapsedSeconds);
        if (Computer.Cycles == before) return;

        _history.Enqueue($"{Cpu.Address:x4} {(Cpu.IsWrite ? 'W' : 'r')} {Cpu.Data:x2}");
        if (_history.Count > HistoryLength) _history.Dequeue();
    }
}

/// <summary>The input and output side of a <see cref="Stepper"/>: it calls these from its main loop.</summary>
internal interface IStepperView
{
    /// <summary>Before the first cycle: set up the screen and the input.</summary>
    void Open();

    /// <summary>Handles whatever the user has pressed or clicked since the last call, without blocking.</summary>
    void PollInput();

    /// <summary>Shows the stepper as it is now.</summary>
    void Draw();

    /// <summary>After the loop ends, even by an exception: put the console back.</summary>
    void Close();
}
