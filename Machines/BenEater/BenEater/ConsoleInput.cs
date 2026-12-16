using System.Runtime.InteropServices;
using ConsoleGUI;
using ConsoleGUI.Space;

namespace BenEater;

/// <summary>
/// Keyboard and mouse for ConsoleGUI. ConsoleGUI draws the controls and routes mouse
/// events to them, but does not read the mouse itself: the program has to give it
/// <see cref="ConsoleManager.MousePosition"/> and <see cref="ConsoleManager.MouseDown"/>.
/// On Windows this reads the console's input records, mouse and keys alike (quick edit is
/// turned off while it runs, or a click would select text instead). Elsewhere: keys only.
/// </summary>
internal sealed class ConsoleInput : IDisposable
{
    private const int StdInputHandle = -10, StdOutputHandle = -11;
    private const uint EnableMouseInput = 0x0010, EnableQuickEditMode = 0x0040,
                       EnableExtendedFlags = 0x0080, EnableVirtualTerminalInput = 0x0200;
    private const ushort KeyEventType = 0x0001, MouseEventType = 0x0002;
    private const uint MouseWheeled = 0x0004, MouseHWheeled = 0x0008;
    private const uint LeftButtonPressed = 0x0001;
    private const uint EnableVirtualTerminalProcessing = 0x0004;

    private readonly bool _windows = OperatingSystem.IsWindows();
    private readonly IntPtr _handle;
    private readonly uint _oldMode;
    private readonly InputRecord[] _buffer = new InputRecord[64];

    public ConsoleInput()
    {
        if (!_windows) return;
        _handle = GetStdHandle(StdInputHandle);
        GetConsoleMode(_handle, out _oldMode);
        uint mode = (_oldMode | EnableMouseInput | EnableExtendedFlags) & ~(EnableQuickEditMode | EnableVirtualTerminalInput);
        SetConsoleMode(_handle, mode);
    }

    /// <summary>
    /// Call this before ConsoleManager.Setup: ConsoleGUI draws with escape codes. Windows Terminal always
    /// obeys them; the old console window prints them as text until the program asks for them.
    /// </summary>
    public static void EnableEscapeCodes()
    {
        if (!OperatingSystem.IsWindows()) return;
        IntPtr output = GetStdHandle(StdOutputHandle);
        if (GetConsoleMode(output, out uint mode))
            SetConsoleMode(output, mode | EnableVirtualTerminalProcessing);
    }

    /// <summary>Handles everything waiting, without blocking: mouse events go to ConsoleGUI, keys to <paramref name="onKey"/>.</summary>
    public void Poll(Action<ConsoleKey> onKey)
    {
        if (!_windows)
        {
            while (Console.KeyAvailable) onKey(Console.ReadKey(intercept: true).Key);
            return;
        }

        while (GetNumberOfConsoleInputEvents(_handle, out uint waiting) && waiting > 0)
        {
            if (!ReadConsoleInput(_handle, _buffer, (uint)_buffer.Length, out uint read)) return;

            for (int i = 0; i < read; i++)
            {
                ref readonly InputRecord record = ref _buffer[i];
                if (record.EventType == KeyEventType)
                {
                    if (record.Key.KeyDown != 0) onKey((ConsoleKey)record.Key.VirtualKeyCode);   // virtual key codes are ConsoleKey values
                }
                else if (record.EventType == MouseEventType)
                {
                    if ((record.Mouse.EventFlags & (MouseWheeled | MouseHWheeled)) != 0) continue;
                    ConsoleManager.MousePosition = new Position(record.Mouse.X, record.Mouse.Y);
                    ConsoleManager.MouseDown = (record.Mouse.ButtonState & LeftButtonPressed) != 0;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_windows) SetConsoleMode(_handle, _oldMode);
    }

    // ---- kernel32

    [StructLayout(LayoutKind.Explicit)]
    private struct InputRecord
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public KeyEventRecord Key;
        [FieldOffset(4)] public MouseEventRecord Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyEventRecord
    {
        public int KeyDown;
        public ushort RepeatCount;
        public ushort VirtualKeyCode;
        public ushort VirtualScanCode;
        public ushort UnicodeChar;
        public uint ControlKeyState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseEventRecord
    {
        public short X, Y;
        public uint ButtonState;
        public uint ControlKeyState;
        public uint EventFlags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleMode(IntPtr handle, out uint mode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleMode(IntPtr handle, uint mode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNumberOfConsoleInputEvents(IntPtr handle, out uint count);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "ReadConsoleInputW")]
    private static extern bool ReadConsoleInput(IntPtr handle, [Out] InputRecord[] buffer, uint length, out uint read);
}
