namespace Minh_01;

// The console side of the stepper: writes one line per cycle, which scrolls away like any other
// console output, and turns keys into the stepper's actions. Stepper.Run drives it from its main loop.
//
// Keys: Space/S step one cycle, G run/pause at 3 Hz, Q/Esc quit.
internal sealed class StepperConsoleView(Stepper stepper) : IStepperView
{
    // What has been written so far
    private long _cycles;
    private bool _paused = true;

    // ---- IStepperView: called by Stepper.Run

    public void Open()
    {
        Console.WriteLine("Ben Eater's 6502, video 1: the processor alone");
        Console.WriteLine("Space/S step  G run/pause  Q/Esc quit");
        Console.WriteLine();
        Console.WriteLine(" cycle  addr   data");
    }

    public void PollInput()
    {
        while (Console.KeyAvailable)
        {
            OnKey(Console.ReadKey(intercept: true).Key);
            Draw(); // after every key, so that quick steps each get their line
        }
    }

    // Writes what is new since the last call.
    public void Draw()
    {
        if (_paused != stepper.IsPaused)
        {
            _paused = stepper.IsPaused;
            Console.WriteLine(_paused ? "Paused" : $"Running at {Stepper.RunHz:0.#} Hz");
        }

        if (_cycles != stepper.Cycles)
        {
            _cycles = stepper.Cycles;
            Console.WriteLine($"{_cycles,6}  {stepper.History.Last()}");
        }
    }

    public void Close()
    {
        // Nothing to put back: the output stays in the console
    }

    // ---- Input

    private void OnKey(ConsoleKey key)
    {
        switch (key)
        {
            case ConsoleKey.Spacebar or ConsoleKey.S: stepper.Step(); break;
            case ConsoleKey.G: stepper.ToggleRun(); break;
            case ConsoleKey.Q or ConsoleKey.Escape: stepper.Quit(); break;
        }
    }
}
