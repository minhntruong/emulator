namespace Mos6545;

/// <summary>
/// Emulation of the MOS 6545-1 CRT controller (CRTC), a pin-compatible MC6845 derivative with
/// an 8-bit status register, a light pen and "transparent" update addressing.
///
/// The model is character-clock accurate: <see cref="Clock"/> is one CCLK pulse, and after each
/// call the output properties (MA, RA, HSYNC, VSYNC, DISPLAY ENABLE, CURSOR) describe that
/// character time.  The CPU side is the usual two-port interface: RS=0 is the address register
/// (write) / status register (read), RS=1 is the data port of the selected register.
///
/// Where the public datasheets are silent (compare points, exact pipeline offsets) the
/// behaviour follows the well-documented MC6845 timing model and is noted as such.
/// </summary>
public sealed class Crtc6545
{
    // ---- Register numbers -------------------------------------------------------------
    public const int HorizontalTotal = 0;
    public const int HorizontalDisplayed = 1;
    public const int HorizontalSyncPosition = 2;
    public const int SyncWidths = 3;
    public const int VerticalTotal = 4;
    public const int VerticalTotalAdjust = 5;
    public const int VerticalDisplayed = 6;
    public const int VerticalSyncPosition = 7;
    public const int ModeControl = 8;
    public const int ScanLines = 9;          // "maximum scan line address"
    public const int CursorStart = 10;
    public const int CursorEnd = 11;
    public const int StartAddressHigh = 12;
    public const int StartAddressLow = 13;
    public const int CursorHigh = 14;
    public const int CursorLow = 15;
    public const int LightPenHigh = 16;
    public const int LightPenLow = 17;
    public const int UpdateAddressHigh = 18;
    public const int UpdateAddressLow = 19;
    public const int UpdateStrobeRegister = 31; // dummy location

    // ---- Status register bits ---------------------------------------------------------
    public const byte StatusVerticalBlank = 0x20;
    public const byte StatusLightPenFull = 0x40;
    public const byte StatusUpdateReady = 0x80;

    // ---- R8 mode control bits ---------------------------------------------------------
    public const byte ModeRowColumn = 0x04;        // 0 = straight binary, 1 = row/column
    public const byte ModeTransparent = 0x08;      // 0 = shared memory, 1 = transparent addressing
    public const byte ModeDisplayEnableSkew = 0x10;
    public const byte ModeCursorSkew = 0x20;
    public const byte ModeUpdateStrobePin = 0x40;  // transparent only: pin 34 is update strobe
    public const byte ModeUpdateInterleave = 0x80; // transparent only: updates in phi2 (else blanking)

    // Bits that actually hold data in each register.
    private static readonly byte[] WriteMask =
    {
        0xFF, 0xFF, 0xFF, 0xFF,       // R0-R3
        0x7F, 0x1F, 0x7F, 0x7F,       // R4-R7
        0xFF, 0x1F,                   // R8, R9
        0x7F, 0x1F,                   // R10 (blink mode + start), R11
        0x3F, 0xFF, 0x3F, 0xFF,       // R12-R15 (14-bit addresses)
        0x00, 0x00,                   // R16, R17: light pen, read-only
        0x3F, 0xFF,                   // R18, R19: update address
    };

    private readonly byte[] _reg = new byte[32];
    private int _addressRegister;

    // Scan state
    private int _hc;            // horizontal character counter
    private int _sl;            // scan line within the character row
    private int _row;           // character row counter
    private int _rowOffset;     // R1 * row, for straight binary addressing
    private bool _inAdjust;
    private int _adjustLeft;
    private bool _vsyncCheckPending = true; // R7 == 0 must start VSYNC on the very first line
    private bool _vsyncActive;
    private int _vsyncLeft;
    private long _frame;

    // Skew pipelines
    private bool _prevDe;
    private bool _prevCursor;

    // Light pen / update
    private bool _lpenLevel;
    private bool _lpenPending;
    private bool _lightPenFull;
    private bool _updatePending;
    private bool _updateReady;
    private int _updateAddress;

    /// <summary>Raised when the chip strobes an update to the display memory (transparent mode); the argument is the 14-bit update address that was output.</summary>
    public event Action<int>? UpdateStrobe;

    // ---- Outputs (valid after each Clock) ---------------------------------------------
    public int MA { get; private set; }
    public int RA { get; private set; }
    public bool HSync { get; private set; }
    public bool VSync { get; private set; }
    public bool DisplayEnable { get; private set; }
    public bool Cursor { get; private set; }

    /// <summary>Total CCLK pulses since construction (not cleared by reset).</summary>
    public long Cycles { get; private set; }

    /// <summary>Completed frames since the last reset.</summary>
    public long Frame => _frame;

    /// <summary>Current character row / scan line / column counters (for inspection).</summary>
    public int Row => _row;
    public int ScanLine => _sl;
    public int Column => _hc;

    /// <summary>Level of the /RES input: true means reset is asserted (pin low).</summary>
    public bool Reset
    {
        get => _resetAsserted;
        set
        {
            _resetAsserted = value;
            if (value) ClearScan();
        }
    }
    private bool _resetAsserted;

    /// <summary>The LPEN input.  A low-to-high transition is latched at the next CCLK.</summary>
    public bool LightPen
    {
        get => _lpenLevel;
        set
        {
            if (value && !_lpenLevel) _lpenPending = true;
            _lpenLevel = value;
        }
    }

    // ---- CPU interface ---------------------------------------------------------------

    /// <summary>The 5-bit address register.</summary>
    public int AddressRegister => _addressRegister;

    /// <summary>Reads at RS=0 return the status register; at RS=1 the selected register.</summary>
    public byte Read(bool rs) => rs ? ReadRegister(_addressRegister) : Status;

    /// <summary>Writes at RS=0 load the address register; at RS=1 the selected register.</summary>
    public void Write(bool rs, byte value)
    {
        if (!rs) _addressRegister = value & 0x1F;
        else WriteRegister(_addressRegister, value);
    }

    /// <summary>The status register: bit 7 update ready, bit 6 LPEN full, bit 5 vertical blank.</summary>
    public byte Status
    {
        get
        {
            int s = 0;
            if (_updateReady) s |= StatusUpdateReady;
            if (_lightPenFull) s |= StatusLightPenFull;
            if (VerticalBlanking) s |= StatusVerticalBlank;
            return (byte)s;
        }
    }

    /// <summary>True while scanning outside the displayed character rows (including vertical adjust).</summary>
    public bool VerticalBlanking => _inAdjust || _row >= _reg[VerticalDisplayed];

    /// <summary>
    /// Reads register <paramref name="index"/>.  R12-R19 are readable; R0-R11 are write-only and
    /// read as 0, as is R31 (which also does not drive the data bus).  Reading R16/R17 clears
    /// the LPEN-full flag; reading R31 clears update ready and requests an update.
    /// </summary>
    public byte ReadRegister(int index)
    {
        index &= 0x1F;
        switch (index)
        {
            case LightPenHigh:
            case LightPenLow:
                _lightPenFull = false;
                return _reg[index];
            case UpdateStrobeRegister:
                TouchUpdateRegister();
                return 0;
            default:
                return index >= StartAddressHigh && index <= UpdateAddressLow ? _reg[index] : (byte)0;
        }
    }

    /// <summary>Writes register <paramref name="index"/>, discarding the bits the register does not implement.</summary>
    public void WriteRegister(int index, byte value)
    {
        index &= 0x1F;
        if (index == UpdateStrobeRegister)
        {
            TouchUpdateRegister();
            return;
        }
        if (index >= WriteMask.Length) return;
        _reg[index] = (byte)(value & WriteMask[index]);
        if (index == UpdateAddressHigh || index == UpdateAddressLow)
            _updateAddress = (_reg[UpdateAddressHigh] << 8) | _reg[UpdateAddressLow];
    }

    /// <summary>The internal 14-bit update address, which auto-increments after every update.</summary>
    public int UpdateAddress => _updateAddress;

    private void TouchUpdateRegister()
    {
        _updateReady = false;
        _updatePending = (_reg[ModeControl] & ModeTransparent) != 0;
    }

    // ---- Convenience accessors -------------------------------------------------------
    public byte this[int index] => _reg[index & 0x1F];

    private int StartAddress => (_reg[StartAddressHigh] << 8) | _reg[StartAddressLow];
    private int CursorAddress => (_reg[CursorHigh] << 8) | _reg[CursorLow];

    /// <summary>Characters per frame line times lines per frame: the number of CCLKs in one frame with the current registers.</summary>
    public long FrameLength =>
        (long)(_reg[HorizontalTotal] + 1) * ((_reg[VerticalTotal] + 1) * (_reg[ScanLines] + 1) + _reg[VerticalTotalAdjust]);

    // ---- Clocking --------------------------------------------------------------------

    /// <summary>
    /// One CCLK pulse.  While /RES is asserted the counters stay cleared and every video output
    /// is low (control registers are unaffected).  Otherwise the outputs are updated for the
    /// current character position and the counters then advance.
    /// </summary>
    public void Clock()
    {
        Cycles++;
        if (_resetAsserted)
        {
            ClearScan();
            return;
        }

        if (_vsyncCheckPending)
        {
            _vsyncCheckPending = false;
            StartVsyncIfDue();
        }

        bool hDisp = _hc < _reg[HorizontalDisplayed];
        bool vDisp = !_inAdjust && _row < _reg[VerticalDisplayed];
        bool de = hDisp && vDisp;

        int ma = ComputeMa();
        MA = ma;
        RA = _sl;

        int hw = _reg[SyncWidths] & 0x0F;
        HSync = hw != 0 && _hc >= _reg[HorizontalSyncPosition] && _hc < _reg[HorizontalSyncPosition] + hw;
        VSync = _vsyncActive;

        bool cursorRaw = de && ma == CursorAddress
                         && _sl >= (_reg[CursorStart] & 0x1F) && _sl <= (_reg[CursorEnd] & 0x1F)
                         && CursorBlinkOn();

        DisplayEnable = (_reg[ModeControl] & ModeDisplayEnableSkew) != 0 ? _prevDe : de;
        Cursor = (_reg[ModeControl] & ModeCursorSkew) != 0 ? _prevCursor : cursorRaw;
        _prevDe = de;
        _prevCursor = cursorRaw;

        if (_lpenPending)
        {
            _lpenPending = false;
            _reg[LightPenHigh] = (byte)((ma >> 8) & 0x3F);
            _reg[LightPenLow] = (byte)ma;
            _lightPenFull = true;
        }

        if (_updatePending)
        {
            // Interleaved updates run in phi2 of every character; otherwise only while blanked.
            bool interleave = (_reg[ModeControl] & ModeUpdateInterleave) != 0;
            if (interleave || !de)
            {
                _updatePending = false;
                int addr = _updateAddress;
                _updateAddress = (_updateAddress + 1) & 0x3FFF;
                _reg[UpdateAddressHigh] = (byte)(_updateAddress >> 8);
                _reg[UpdateAddressLow] = (byte)_updateAddress;
                _updateReady = true;
                UpdateStrobe?.Invoke(addr);
            }
        }

        Advance();
    }

    private bool CursorBlinkOn()
    {
        switch ((_reg[CursorStart] >> 5) & 3)
        {
            case 0: return true;                    // steady
            case 1: return false;                   // no cursor
            case 2: return (_frame & 8) == 0;       // 1/16 field rate
            default: return (_frame & 16) == 0;     // 1/32 field rate
        }
    }

    private int ComputeMa()
    {
        if ((_reg[ModeControl] & ModeRowColumn) != 0)
        {
            // Row/column: MA0-7 are the column, MA8-13 the row.
            int rowPart = (_reg[StartAddressHigh] + _row) & 0x3F;
            int colPart = (_reg[StartAddressLow] + _hc) & 0xFF;
            return (rowPart << 8) | colPart;
        }
        return (StartAddress + _rowOffset + _hc) & 0x3FFF;
    }

    private void Advance()
    {
        if (_hc != _reg[HorizontalTotal])
        {
            _hc++;
            return;
        }

        // End of a scan line.
        _hc = 0;
        if (_vsyncActive && --_vsyncLeft <= 0) _vsyncActive = false;

        if (!_inAdjust)
        {
            if (_sl == _reg[ScanLines])
            {
                _sl = 0;
                if (_row == _reg[VerticalTotal])
                {
                    if (_reg[VerticalTotalAdjust] != 0)
                    {
                        _inAdjust = true;
                        _adjustLeft = _reg[VerticalTotalAdjust];
                    }
                    else NewFrame();
                }
                else
                {
                    _row++;
                    _rowOffset += _reg[HorizontalDisplayed];
                }
            }
            else _sl++;
        }
        else
        {
            _sl++;
            if (--_adjustLeft <= 0) NewFrame();
        }

        StartVsyncIfDue();
    }

    private void StartVsyncIfDue()
    {
        if (!_inAdjust && _sl == 0 && _row == _reg[VerticalSyncPosition] && !_vsyncActive)
        {
            _vsyncActive = true;
            int vw = (_reg[SyncWidths] >> 4) & 0x0F;
            _vsyncLeft = vw == 0 ? 16 : vw;   // 0 means 16 scan lines
        }
    }

    private void NewFrame()
    {
        _row = 0;
        _sl = 0;
        _rowOffset = 0;
        _inAdjust = false;
        _adjustLeft = 0;
        _frame++;
    }

    private void ClearScan()
    {
        _hc = _sl = _row = _rowOffset = 0;
        _inAdjust = false;
        _adjustLeft = 0;
        _vsyncActive = false;
        _vsyncLeft = 0;
        _vsyncCheckPending = true;
        _frame = 0;
        _prevDe = _prevCursor = false;
        _lpenPending = false;
        _updatePending = false;
        MA = RA = 0;
        HSync = VSync = DisplayEnable = Cursor = false;
    }
}
