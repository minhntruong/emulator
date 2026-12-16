using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using BenEater;   // ConsoleInput
using ConsoleGUI;
using ConsoleGUI.Controls;
using ConsoleGUI.Data;
using ConsoleGUI.Space;

namespace BenEater_01;

/// <summary>
/// The computer in a ConsoleGUI window: what is on the bus, the last few cycles, and the
/// clock's buttons. It starts paused, like Ben's clock module in single-step mode.
///
/// Keys: Space/S step one cycle, G run/pause at 3 Hz, Q/Esc quit.
/// </summary>
internal sealed class StepperWindow(Computer computer)
{
    private const double RunHz = 3.0;
    private const int HistoryLines = 10;

    private static readonly Color Panel = new(30, 30, 40);
    private static readonly Color ButtonBack = new(60, 60, 95), ButtonOver = new(90, 90, 140), ButtonDown = new(140, 140, 200);
    private static readonly Color Dim = new(140, 140, 150);

    private readonly TextBlock _address = new() { Color = Color.White }, _rw = new() { Color = Color.White }, _data = new() { Color = Color.White };
    private readonly TextBlock _status = new(), _runLabel = new();
    private readonly TextBlock[] _historyLines = new TextBlock[HistoryLines];
    private readonly Queue<string> _history = new();

    private bool _quit;

    public void Run()
    {
        computer.Clock.TargetCpuHz = RunHz;
        computer.Clock.IsPaused = true;

        ConsoleInput.EnableEscapeCodes();
        ConsoleManager.Setup();
        ConsoleManager.Content = BuildWindow();
        try
        {
            using var input = new ConsoleInput();
            var time = Stopwatch.StartNew();
            while (!_quit)
            {
                input.Poll(OnKey);

                double elapsed = time.Elapsed.TotalSeconds;
                time.Restart();
                Advance(elapsed);

                Refresh();
                ConsoleManager.AdjustBufferSize();
                Thread.Sleep(10);
            }
        }
        finally
        {
            Console.ResetColor();
            Console.Clear();
            Console.CursorVisible = true;
        }
    }

    // ---- Actions: from the buttons and the keys alike

    private void Step()
    {
        computer.Clock.IsPaused = true;
        computer.Clock.StepCpuCycle();
        Advance(0);   // now, not in the main loop: two quick presses must be two steps
    }

    private void ToggleRun() => computer.Clock.IsPaused = !computer.Clock.IsPaused;
    private void Quit() => _quit = true;

    private void OnKey(ConsoleKey key)
    {
        switch (key)
        {
            case ConsoleKey.Spacebar or ConsoleKey.S: Step(); break;
            case ConsoleKey.G: ToggleRun(); break;
            case ConsoleKey.Q or ConsoleKey.Escape: Quit(); break;
        }
    }

    /// <summary>Lets the clock run for this long. At 3 Hz that is never more than one cycle, so none is missed here.</summary>
    private void Advance(double elapsedSeconds)
    {
        long before = computer.Cycles;
        computer.Tick(elapsedSeconds);
        if (computer.Cycles == before) return;

        _history.Enqueue($"{computer.Cpu.AB:x4} {(computer.Cpu.WE ? 'W' : 'r')} {Data:x2}");
        if (_history.Count > HistoryLines) _history.Dequeue();
    }

    /// <summary>The data bus: what the processor writes, or the wired-in byte it reads.</summary>
    private byte Data => computer.Cpu.WE ? computer.Cpu.DO : Computer.DataInput;

    // ---- The window

    private IControl BuildWindow()
    {
        for (int i = 0; i < HistoryLines; i++) _historyLines[i] = new TextBlock { Color = Dim };

        var buttons = new HorizontalStackPanel
        {
            Children = new[]
            {
                MakeButton(new TextBlock { Text = "Step" }, Step),
                MakeButton(_runLabel, ToggleRun),
                MakeButton(new TextBlock { Text = "Quit" }, Quit),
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
        bool started = computer.Cycles > 0;
        _address.Text = $"Address  {(started ? computer.Cpu.AB.ToString("x4") : "----")}";
        _rw.Text = $"R/W      {(!started ? "----" : computer.Cpu.WE ? "write" : "read ")}";
        _data.Text = $"Data     {(started ? Data.ToString("x2") : "--")}";

        _runLabel.Text = computer.Clock.IsPaused ? "Run 3 Hz" : "Pause   ";
        _status.Text = $"{(computer.Clock.IsPaused ? "paused" : "running at 3 Hz")}, cycle {computer.Cycles:N0}";

        int line = 0;
        foreach (string cycle in _history) _historyLines[line++].Text = cycle;
    }
}
