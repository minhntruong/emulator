using System.Text;

namespace BenEater;

// The HD44780 character LCD (16x2) of Ben Eater's computer.
//
// It is not on the processor's bus. It watches its own pins (RS, RW, E and
// DB0-DB7), which are wired to the VIA's ports; see LcdWiring. Like the real
// chip it takes a byte when E goes from high to low, and while E is high with
// RW = 1 it drives the data pins itself (busy flag and address, or a byte of
// display memory).
//
// 8-bit and 4-bit modes both work. In 4-bit mode only DB4-DB7 carry data, and
// each byte comes as two halves, the high half first.
public sealed class Lcd44780
{
    public const int Columns = 16;
    public const int Rows = 2;

    // ---- Memory. DDRAM addresses run $00-$27 on line 1 and $40-$67 on line 2
    // (one line of $00-$4F in 1-line mode); 128 cells is enough for both.
    private readonly byte[] _ddram = new byte[128];
    private readonly byte[] _cgram = new byte[64];
    private bool _addressInCgram;

    /// <summary>AC: where the next byte goes or comes from.</summary>
    public byte AddressCounter { get; private set; }

    // ---- Settings the program makes
    public bool EightBitMode { get; private set; } = true;   // DL: power-on is 8-bit
    public bool TwoLines { get; private set; }               // N
    public bool LargeFont { get; private set; }              // F (5x10)
    public bool DisplayOn { get; private set; }              // D
    public bool CursorOn { get; private set; }               // C
    public bool CursorBlink { get; private set; }            // B
    public bool Increment { get; private set; } = true;      // I/D
    public bool ShiftDisplay { get; private set; }           // S
    /// <summary>How far the whole display has been shifted left, in cells.</summary>
    public int DisplayShift { get; private set; }

    // ---- The busy flag. A real HD44780 needs about 37 us per instruction and
    // 1.52 ms to clear or go home. Off by default: a program that does not wait
    // still works. Turn it on to test a program's lcd_wait loop.
    public bool SimulateBusy { get; set; }
    /// <summary>Processor cycles in one microsecond: 1 for Ben's 1 MHz clock.</summary>
    public double CyclesPerMicrosecond { get; set; } = 1.0;
    private long _busyCycles;
    public bool Busy => _busyCycles > 0;

    // ---- The pins, as they were on the last call
    private bool _eBefore;
    private byte? _firstHalf;      // 4-bit mode: the high half, waiting for the low one
    private bool _readSecondHalf;  // 4-bit mode: which half the next read gives

    /// <summary>The data pins the LCD drives, or null when it does not drive them
    /// (it only does while E is high and RW = 1).</summary>
    public byte? DataOut { get; private set; }

    /// <summary>Every command and character received, in order: handy in tests.</summary>
    public List<(bool isData, byte value)> Log { get; } = new();

    public Lcd44780()
    {
        Array.Fill(_ddram, (byte)' ');
    }

    /// <summary>
    /// Look at the pins. Call it whenever they may have changed: every tick is fine.
    /// </summary>
    /// <param name="data">DB0-DB7. In 4-bit mode only DB4-DB7 are used.</param>
    public void Update(bool rs, bool rw, bool e, byte data)
    {
        bool fell = _eBefore && !e;
        _eBefore = e;

        // While E is high and RW = 1, the LCD puts a byte on its pins.
        DataOut = e && rw ? ReadValue(rs) : null;

        if (!fell) return;

        if (rw)
        {
            // A read is over. Reading data moves the address on; reading the
            // busy flag does not. In 4-bit mode, only after the second half.
            if (!EightBitMode)
            {
                _readSecondHalf = !_readSecondHalf;
                if (_readSecondHalf) return;
            }
            if (rs) MoveAddress(Increment);
            return;
        }

        // A write. In 4-bit mode, put the two halves together first.
        byte value;
        if (EightBitMode)
        {
            value = data;
        }
        else if (_firstHalf is null)
        {
            _firstHalf = (byte)(data & 0xF0);
            return;
        }
        else
        {
            value = (byte)(_firstHalf.Value | (data >> 4));
            _firstHalf = null;
        }

        Log.Add((rs, value));
        if (rs) WriteData(value);
        else Command(value);
    }

    /// <summary>One processor cycle passes: the busy flag counts down.</summary>
    public void Step()
    {
        if (_busyCycles > 0) _busyCycles--;
    }

    private byte ReadValue(bool rs)
    {
        byte full = rs
            ? (_addressInCgram ? _cgram[AddressCounter & 0x3F] : _ddram[AddressCounter & 0x7F])
            : (byte)((Busy ? 0x80 : 0x00) | (AddressCounter & 0x7F));
        if (EightBitMode) return full;
        // 4-bit mode: the high half on DB4-DB7 first, then the low half.
        return _readSecondHalf ? (byte)(full << 4) : (byte)(full & 0xF0);
    }

    private void Command(byte c)
    {
        if ((c & 0x80) != 0)
        {
            // Set DDRAM address
            _addressInCgram = false;
            AddressCounter = (byte)(c & 0x7F);
            BeBusy(37);
        }
        else if ((c & 0x40) != 0)
        {
            // Set CGRAM address
            _addressInCgram = true;
            AddressCounter = (byte)(c & 0x3F);
            BeBusy(37);
        }
        else if ((c & 0x20) != 0)
        {
            // Function set: DL, N, F
            bool eight = (c & 0x10) != 0;
            if (eight != EightBitMode) { _firstHalf = null; _readSecondHalf = false; }
            EightBitMode = eight;
            TwoLines = (c & 0x08) != 0;
            LargeFont = (c & 0x04) != 0;
            BeBusy(37);
        }
        else if ((c & 0x10) != 0)
        {
            // Cursor or display shift: S/C, R/L
            bool display = (c & 0x08) != 0;
            bool right = (c & 0x04) != 0;
            if (display) DisplayShift += right ? -1 : 1;
            else MoveAddress(right);
            BeBusy(37);
        }
        else if ((c & 0x08) != 0)
        {
            // Display on/off control: D, C, B
            DisplayOn = (c & 0x04) != 0;
            CursorOn = (c & 0x02) != 0;
            CursorBlink = (c & 0x01) != 0;
            BeBusy(37);
        }
        else if ((c & 0x04) != 0)
        {
            // Entry mode set: I/D, S
            Increment = (c & 0x02) != 0;
            ShiftDisplay = (c & 0x01) != 0;
            BeBusy(37);
        }
        else if ((c & 0x02) != 0)
        {
            // Return home
            _addressInCgram = false;
            AddressCounter = 0;
            DisplayShift = 0;
            BeBusy(1520);
        }
        else if (c == 0x01)
        {
            // Clear display
            Array.Fill(_ddram, (byte)' ');
            _addressInCgram = false;
            AddressCounter = 0;
            DisplayShift = 0;
            Increment = true;
            BeBusy(1520);
        }
    }

    private void WriteData(byte b)
    {
        if (_addressInCgram)
        {
            _cgram[AddressCounter & 0x3F] = b;
            AddressCounter = (byte)((AddressCounter + (Increment ? 1 : -1)) & 0x3F);
        }
        else
        {
            _ddram[AddressCounter & 0x7F] = b;
            MoveAddress(Increment);
            if (ShiftDisplay) DisplayShift += Increment ? 1 : -1;
        }
        BeBusy(41);
    }

    // DDRAM addresses skip the gaps: in 2-line mode $27 is followed by $40,
    // and $67 by $00.
    private void MoveAddress(bool forward)
    {
        if (_addressInCgram)
        {
            AddressCounter = (byte)((AddressCounter + (forward ? 1 : -1)) & 0x3F);
            return;
        }
        int a = AddressCounter;
        if (TwoLines)
        {
            a = forward
                ? a switch { 0x27 => 0x40, 0x67 => 0x00, _ => a + 1 }
                : a switch { 0x00 => 0x67, 0x40 => 0x27, _ => a - 1 };
        }
        else
        {
            a = forward ? (a >= 0x4F ? 0 : a + 1) : (a == 0 ? 0x4F : a - 1);
        }
        AddressCounter = (byte)a;
    }

    private void BeBusy(int microseconds)
    {
        if (SimulateBusy) _busyCycles = (long)Math.Ceiling(microseconds * CyclesPerMicrosecond);
    }

    /// <summary>The byte at a DDRAM address (for tests and for drawing).</summary>
    public byte PeekDdram(int address) => _ddram[address & 0x7F];

    /// <summary>The 16 characters a person would see on a line (0 or 1).
    /// Blank when the display is off, or for line 1 in 1-line mode.</summary>
    public string Line(int row)
    {
        if (!DisplayOn || (row == 1 && !TwoLines)) return new string(' ', Columns);

        int lineLength = TwoLines ? 40 : 80;
        int lineStart = row == 0 ? 0x00 : 0x40;
        var sb = new StringBuilder(Columns);
        for (int col = 0; col < Columns; col++)
        {
            int offset = ((col + DisplayShift) % lineLength + lineLength) % lineLength;
            sb.Append(ToChar(_ddram[lineStart + offset]));
        }
        return sb.ToString();
    }

    /// <summary>Both lines, one under the other.</summary>
    public override string ToString() => Line(0) + "\n" + Line(1);

    // The A00 character ROM is ASCII from $20 to $7D, with a few differences.
    private static char ToChar(byte b) => b switch
    {
        < 0x08 => (char)('0' + b),   // user-defined characters 0-7: shown as their number
        0x5C => '¥',                 // the A00 ROM has yen where ASCII has backslash
        0x7E => '→',
        0x7F => '←',
        0xDF => '°',
        >= 0x20 and <= 0x7D => (char)b,
        _ => '▒',
    };
}

/// <summary>
/// Which VIA pins go to which LCD pins.
/// </summary>
public sealed record LcdWiring(
    bool ControlOnPortA,   // RS/RW/E on port A (true) or port B (false)
    byte Rs,               // bit masks of RS, RW and E on their port
    byte Rw,
    byte E,
    bool DataOnPortB,      // the data pins are on port B
    int DataShift,         // port bit 0 goes to LCD pin DB(0 + DataShift)
    byte DataMask)         // port bits that are wired to data pins
{
    /// <summary>Ben's first LCD videos: DB0-DB7 = PB0-PB7, E = PA7, RW = PA6, RS = PA5.</summary>
    public static LcdWiring EightBit { get; } =
        new(ControlOnPortA: true, Rs: 0x20, Rw: 0x40, E: 0x80,
            DataOnPortB: true, DataShift: 0, DataMask: 0xFF);

    /// <summary>4-bit mode, everything on port B: DB4-DB7 = PB0-PB3, RS = PB4,
    /// RW = PB5, E = PB6. Check this against the schematic of the video you
    /// follow before relying on it.</summary>
    public static LcdWiring FourBitPortB { get; } =
        new(ControlOnPortA: false, Rs: 0x10, Rw: 0x20, E: 0x40,
            DataOnPortB: true, DataShift: 4, DataMask: 0x0F);

    /// <summary>Port pins to LCD pins. LCD data pins with no wire read as 1
    /// (the HD44780 has pull-ups on them).</summary>
    public (bool rs, bool rw, bool e, byte data) ToLcd(byte pinsA, byte pinsB)
    {
        byte control = ControlOnPortA ? pinsA : pinsB;
        byte dataPort = DataOnPortB ? pinsB : pinsA;
        byte wired = (byte)(DataMask << DataShift);
        byte data = (byte)((((dataPort & DataMask) << DataShift) & wired) | (~wired & 0xFF));
        return ((control & Rs) != 0, (control & Rw) != 0, (control & E) != 0, data);
    }

    /// <summary>What the LCD drives back onto the port the data pins are on:
    /// (bits it drives, their values).</summary>
    public (byte mask, byte value) FromLcd(byte lcdData) =>
        (DataMask, (byte)((lcdData >> DataShift) & DataMask));
}
