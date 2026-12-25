using System.Diagnostics;
using Minh6502_Core;

namespace Minh_01;

// The simulation behind the window: the computer, its clock, and the last few bus cycles.
// It starts paused, like Ben's clock module in single-step mode.
// It runs the main loop; what the user sees and presses goes through an IStepperView, so nothing
// here touches the console.
internal sealed class Stepper
{
    public const double RunHz = 3.0;
    public const int HistoryLength = 10;

    private readonly Queue<string> _history = new();
    private bool _quit;

    public Stepper(Computer computer)
    {
        Computer = computer;
        Computer.Clock.TargetHz = RunHz;
        Computer.Clock.IsPaused = true;
    }

    public Computer Computer { get; }
    public ICpu Cpu => Computer.Cpu;
    public long Cycles => Computer.Cycles;
    public bool IsPaused => Computer.Clock.IsPaused;
    public bool HasStarted => Computer.Cycles > 0;

    // The last HistoryLength bus cycles, oldest first.
    public IReadOnlyCollection<string> History => _history;

    public void Step()
    {
        Computer.Clock.IsPaused = true;
        Computer.Clock.StepCycle();
        Advance(0);   // now, not in the main loop: two quick presses must be two steps
    }

    public void ToggleRun() => Computer.Clock.IsPaused = !Computer.Clock.IsPaused;
    public void Quit() => _quit = true;

    // Runs until Quit: reads input, lets the clock run for the time that passed, redraws.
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

    // Lets the clock run for this long. At 3 Hz that is never more than one cycle, so none is missed here.
    public void Advance(double elapsedSeconds)
    {
        long before = Computer.Cycles;
        Computer.Tick(elapsedSeconds);
        if (Computer.Cycles == before) return;

        _history.Enqueue($"{Cpu.Pins.Address:x4} r {Cpu.Pins.Data:x2}");
        if (_history.Count > HistoryLength) _history.Dequeue();
    }
}

// The input and output side of a Stepper: it calls these from its main loop.
internal interface IStepperView
{
    // Before the first cycle: set up the screen and the input.
    void Open();

    // Handles whatever the user has pressed or clicked since the last call, without blocking.
    void PollInput();

    // Shows the stepper as it is now.
    void Draw();

    // After the loop ends, even by an exception: put the console back.
    void Close();
}
