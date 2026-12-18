using ConsoleGUI;
using ConsoleGUI.Controls;
using ConsoleGUI.Data;
using ConsoleGUI.Space;

namespace BenEater_01;

/// <summary>
/// The console side of the stepper: draws a <see cref="Stepper"/> in a ConsoleGUI window and
/// turns keys and button clicks into its actions. <see cref="Stepper.Run"/> drives it from its main loop.
///
/// Keys: Space/S step one cycle, G run/pause at 3 Hz, Q/Esc quit.
/// </summary>
internal sealed class StepperConsoleView(Stepper stepper) : IStepperView
{
    private static readonly Color Panel = new(30, 30, 40);
    private static readonly Color ButtonBack = new(60, 60, 95), ButtonOver = new(90, 90, 140), ButtonDown = new(140, 140, 200);
    private static readonly Color Dim = new(140, 140, 150);

    private readonly TextBlock _address = new() { Color = Color.White }, _rw = new() { Color = Color.White }, _data = new() { Color = Color.White };
    private readonly TextBlock _status = new(), _runLabel = new();
    private readonly TextBlock[] _historyLines = new TextBlock[Stepper.HistoryLength];

    private ConsoleInput? _input;

    // ---- IStepperView: called by Stepper.Run

    public void Open()
    {
        ConsoleInput.EnableEscapeCodes();
        ConsoleManager.Setup();
        ConsoleManager.Content = BuildWindow();
        _input = new ConsoleInput();
    }

    public void PollInput() => _input?.Poll(OnKey);

    public void Draw()
    {
        Refresh();
        ConsoleManager.AdjustBufferSize();
    }

    public void Close()
    {
        _input?.Dispose();   // gives the console its old mode back
        _input = null;
        Console.ResetColor();
        Console.Clear();
        Console.CursorVisible = true;
    }

    // ---- Input: the buttons and the keys do the same things

    private void OnKey(ConsoleKey key)
    {
        switch (key)
        {
            case ConsoleKey.Spacebar or ConsoleKey.S: stepper.Step(); break;
            case ConsoleKey.G: stepper.ToggleRun(); break;
            case ConsoleKey.Q or ConsoleKey.Escape: stepper.Quit(); break;
        }
    }

    // ---- Output: the window

    private IControl BuildWindow()
    {
        for (int i = 0; i < _historyLines.Length; i++) _historyLines[i] = new TextBlock { Color = Dim };

        var buttons = new HorizontalStackPanel
        {
            Children = new[]
            {
                MakeButton(new TextBlock { Text = "Step" }, stepper.Step),
                MakeButton(_runLabel, stepper.ToggleRun),
                MakeButton(new TextBlock { Text = "Quit" }, stepper.Quit),
            },
        };

        return new Background
        {
            Color = Panel,
            Content = new Margin
            {
                Offset = new Offset(1, 1, 1, 0),
                Content = new VerticalStackPanel
                {
                    Children = new IControl[]
                    {
                        new TextBlock { Text = "Ben Eater's 6502, video 1: the processor alone", Color = Color.White },
                        new TextBlock { Text = "" },
                        MakeBox(24, _address, _rw, _data),
                        new TextBlock { Text = "" },
                        new Boundary { Height = 1, Content = buttons },   // or the row fills the rest of the window
                        new TextBlock { Text = "" },
                        _status,
                        new TextBlock { Text = "Space/S step  G run/pause  Q/Esc quit", Color = Dim },
                        new TextBlock { Text = "" },
                        MakeBox(24, _historyLines),
                    },
                },
            },
        };
    }

    private static IControl MakeBox(int width, params IControl[] lines) => new Boundary
    {
        Width = width,
        Content = new Border
        {
            BorderStyle = BorderStyle.Single,
            Content = new Margin
            {
                Offset = new Offset(1, 0, 1, 0),
                Content = new VerticalStackPanel { Children = lines },
            },
        },
    };

    private static IControl MakeButton(TextBlock label, Action onClick)
    {
        var button = new Button
        {
            MouseOverColor = ButtonOver,
            MouseDownColor = ButtonDown,
            Content = new Background
            {
                Color = ButtonBack,
                Content = new Margin { Offset = new Offset(1, 0, 1, 0), Content = label },
            },
        };
        button.Clicked += (_, _) => onClick();
        return new Margin { Offset = new Offset(0, 0, 1, 0), Content = button };
    }

    private void Refresh()
    {
        var cpu = stepper.Cpu;
        bool started = stepper.HasStarted;
        _address.Text = $"Address  {(started ? cpu.Address.ToString("x4") : "----")}";
        _rw.Text = $"R/W      {(!started ? "----" : cpu.IsWrite ? "write" : "read ")}";
        _data.Text = $"Data     {(started ? cpu.Data.ToString("x2") : "--")}";

        string rate = $"{Stepper.RunHz:0.#} Hz";
        _runLabel.Text = stepper.IsPaused ? $"Run {rate}" : "Pause   ";
        _status.Text = $"{cpu.Name}: {(stepper.IsPaused ? "paused" : $"running at {rate}")}, cycle {stepper.Cycles:N0}";

        int line = 0;
        foreach (string cycle in stepper.History) _historyLines[line++].Text = cycle;
    }
}
