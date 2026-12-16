using System.Diagnostics;
using ConsoleGUI;
using ConsoleGUI.Controls;
using ConsoleGUI.Data;
using ConsoleGUI.Space;
using FluentAssembler;   // Disassembler

namespace BenEater;

/// <summary>
/// Ben Eater's computer in a ConsoleGUI window. It starts paused, like Ben's clock module
/// in single-step mode: each click on "Step" is one clock cycle. "Step instr" runs to the
/// next instruction, and "Run" lets the clock go at about 1 MHz until "Pause".
///
/// Keys: Space/S step a cycle, Enter/I step an instruction, G run/pause,
/// B press/release the CA1 button, R reset, Q/Esc quit.
/// </summary>
internal sealed class StepperGui(BenEaterComputer computer, LcdWebView? webView = null, bool startRunning = false)
{
    private const long RunBatch = 20_000;   // cycles per batch while running: 20 ms at 1 MHz

    private static readonly Color Panel = new(30, 30, 40);
    private static readonly Color LcdBack = new(40, 70, 160), LcdText = new(230, 240, 255);
    private static readonly Color ButtonBack = new(60, 60, 95), ButtonOver = new(90, 90, 140), ButtonDown = new(140, 140, 200);
    private static readonly Color Dim = new(140, 140, 150);

    private readonly TextBlock _lcd0 = new() { Color = LcdText }, _lcd1 = new() { Color = LcdText };
    private readonly TextBlock _registers = new(), _flags = new(), _state = new(), _bus = new(), _instruction = new(), _status = new();
    private readonly TextBlock _lcdStatus = new() { Color = Dim };
    private readonly TextBlock _runLabel = new(), _buttonLabel = new();

    private bool _running, _quit;
    private readonly Stopwatch _runClock = new();
    private long _runStartCycles;

    public void Run()
    {
        ConsoleInput.EnableEscapeCodes();
        ConsoleManager.Setup();
        ConsoleManager.Content = BuildWindow();
        if (startRunning) Go();
        try
        {
            using var input = new ConsoleInput();
            while (!_quit)
            {
                input.Poll(OnKey);
                if (_running) RunPaced();
                else Thread.Sleep(10);

                Refresh();
                ConsoleManager.AdjustBufferSize();
            }
        }
        finally
        {
            Console.Clear();
            Console.CursorVisible = true;
        }
    }

    // ---- Actions: from the buttons and the keys alike

    private void StepCycle() { Pause(); computer.Tick(); }
    private void StepInstruction() { Pause(); computer.StepInstruction(); }
    private void ToggleRun() { if (_running) Pause(); else Go(); }
    private void ToggleButton() => computer.Button = !computer.Button;
    private void Reset() { Pause(); computer.Reset(); }
    private void Quit() => _quit = true;

    private void Go()
    {
        _running = true;
        _runStartCycles = computer.Cycles;
        _runClock.Restart();
    }

    private void Pause() => _running = false;

    private void OnKey(ConsoleKey key)
    {
        switch (key)
        {
            case ConsoleKey.Spacebar or ConsoleKey.S: StepCycle(); break;
            case ConsoleKey.Enter or ConsoleKey.I: StepInstruction(); break;
            case ConsoleKey.G: ToggleRun(); break;
            case ConsoleKey.B: ToggleButton(); break;
            case ConsoleKey.R: Reset(); break;
            case ConsoleKey.Q or ConsoleKey.Escape: Quit(); break;
        }
    }

    /// <summary>One batch of cycles, then wait so that on average the clock runs at 1 MHz.</summary>
    private void RunPaced()
    {
        computer.Run(RunBatch);
        long aheadMs = (computer.Cycles - _runStartCycles) / 1000 - _runClock.ElapsedMilliseconds;
        if (aheadMs > 0) Thread.Sleep((int)aheadMs);
    }

    // ---- The window

    private IControl BuildWindow()
    {
        var lcd = new Boundary
        {
            Width = 18,
            Content = new Border
            {
                BorderStyle = BorderStyle.Double,
                Content = new Background
                {
                    Color = LcdBack,
                    Content = new VerticalStackPanel { Children = new IControl[] { _lcd0, _lcd1 } },
                },
            },
        };

        var cpu = new Boundary
        {
            Width = 46,
            Content = new Border
            {
                BorderStyle = BorderStyle.Single,
                Content = new Margin
                {
                    Offset = new Offset(1, 0, 1, 0),
                    Content = new VerticalStackPanel
                    {
                        Children = new IControl[] { _registers, _flags, _state, _bus, _instruction },
                    },
                },
            },
        };

        var buttons = new HorizontalStackPanel
        {
            Children = new[]
            {
                MakeButton(new TextBlock { Text = "Step" }, StepCycle),
                MakeButton(new TextBlock { Text = "Step instr" }, StepInstruction),
                MakeButton(_runLabel, ToggleRun),
                MakeButton(_buttonLabel, ToggleButton),
                MakeButton(new TextBlock { Text = "Reset" }, Reset),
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
                        new TextBlock { Text = "Ben Eater's 6502 computer  (Arlet core)", Color = Color.White },
                        new TextBlock { Text = "" },
                        lcd,
                        _lcdStatus,
                        cpu,
                        new TextBlock { Text = "" },
                        new Boundary { Height = 1, Content = buttons },   // or the row fills the rest of the window
                        new TextBlock { Text = "" },
                        _status,
                        new TextBlock { Text = "Space/S step  Enter/I instr  G run  B button  R reset  Q quit", Color = Dim },
                    },
                },
            },
        };
    }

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
        var cpu = computer.Cpu;

        var lcd = computer.Lcd;
        _lcd0.Text = LcdLine(lcd, 0);
        _lcd1.Text = LcdLine(lcd, 1);
        _lcdStatus.Text = $"LCD: display {(lcd.DisplayOn ? "on " : "off")}  cursor {(lcd.CursorOn ? "on " : "off")}  " +
                          $"{(lcd.Busy ? "busy " : "ready")}  AC {lcd.AddressCounter:X2}";

        _registers.Text = $"PC {cpu.PC:X4}   A {cpu.A:X2}   X {cpu.X:X2}   Y {cpu.Y:X2}   S {cpu.S:X2}";
        _flags.Text = $"P  {cpu.P:X2}     {Flag(cpu.N, 'N')}{Flag(cpu.V, 'V')}--{Flag(cpu.D, 'D')}{Flag(cpu.I, 'I')}{Flag(cpu.Z, 'Z')}{Flag(cpu.C, 'C')}";
        _state.Text = $"State {cpu.State,-7}  cycle {computer.Cycles:N0}";
        _bus.Text = $"Bus   {cpu.AB:X4} {(cpu.WE ? "write" : "read ")} {computer.DataBus:X2}   {Device(cpu.AB)}";

        ushort at = computer.InstructionAddress;
        _instruction.Text = $"Instr {at:X4}  {Disassembler.Disassemble(computer.Peek, at, out _)}";

        _runLabel.Text = _running ? "Pause" : "Run  ";
        _buttonLabel.Text = computer.Button ? "Release CA1" : "Press CA1  ";
        _status.Text = (_running ? "running at about 1 MHz" : "paused: single step") +
                       (computer.Button ? "    CA1 button held down" : "");

        webView?.Update(computer.Lcd);
    }

    /// <summary>A line of the LCD as a person sees it, with the cursor as '_' when it is on and over a blank.</summary>
    private static string LcdLine(Lcd44780 lcd, int row)
    {
        string text = lcd.Line(row);
        if (!lcd.DisplayOn || !lcd.CursorOn) return text;

        int lineStart = row == 0 ? 0x00 : 0x40;
        int lineLength = lcd.TwoLines ? 40 : 80;
        int offset = lcd.AddressCounter - lineStart;
        if (offset < 0 || offset >= lineLength) return text;

        int col = ((offset - lcd.DisplayShift) % lineLength + lineLength) % lineLength;
        if (col >= Lcd44780.Columns || text[col] != ' ') return text;
        return text[..col] + "_" + text[(col + 1)..];
    }

    private static char Flag(bool set, char name) => set ? name : char.ToLowerInvariant(name);

    private static string Device(ushort address) =>
        BenEaterComputer.RamSelected(address) ? "RAM" :
        BenEaterComputer.ViaSelected(address) ? "VIA" :
        BenEaterComputer.RomSelected(address) ? "ROM" : "-";
}
