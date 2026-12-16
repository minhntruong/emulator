namespace PetEmulator;

/// <summary>
/// A minimal MOS 6520 PIA (Peripheral Interface Adapter), just enough for the PET's
/// Kernal to talk to without hanging: it remembers the data direction and output
/// registers, tracks the CA1/CB1 interrupt flags (bits 7/3 of the control registers,
/// set by <see cref="SetCa1"/>/<see cref="SetCb1"/> and cleared when the CPU reads the
/// associated data register, as on real hardware), and otherwise reads back whatever
/// was last written (there is no real keyboard matrix or IEEE-488 bus behind it).
/// </summary>
internal sealed class Pia
{
    private byte _ora, _orb, _ddra, _ddrb, _cra, _crb;
    private bool _ca1, _cb1;

    /// <summary>Input level presented to port A/B when the corresponding DDR bit is an input (0).
    /// Defaults to all-ones: "no key pressed" / idle bus.</summary>
    public byte PortAInput { get; set; } = 0xFF;
    public byte PortBInput { get; set; } = 0xFF;

    /// <summary>The level actually driven on port A: the output register bits for pins
    /// configured as outputs, and the input level (pulled high) for pins configured as inputs.
    /// Useful for peripherals (like the keyboard matrix) that need to see what the CPU last
    /// told this port to output, regardless of which port register the CPU is reading back.</summary>
    public byte PortAOutput => (byte)((_ora & _ddra) | (PortAInput & ~_ddra));

    /// <summary>Same as <see cref="PortAOutput"/> but for port B.</summary>
    public byte PortBOutput => (byte)((_orb & _ddrb) | (PortBInput & ~_ddrb));

    public byte Read(int register)
    {
        switch (register & 0x03)
        {
            case 0: // ORA/DDRA, selected by CRA bit 2
                if ((_cra & 0x04) == 0) return _ddra;
                _cra &= 0x7F; // reading the data register clears the CA1 interrupt flag
                return (byte)((_ora & _ddra) | (PortAInput & ~_ddra));
            case 1:
                return _cra;
            case 2: // ORB/DDRB, selected by CRB bit 2
                if ((_crb & 0x04) == 0) return _ddrb;
                _crb &= 0x7F; // reading the data register clears the CB1 interrupt flag
                return (byte)((_orb & _ddrb) | (PortBInput & ~_ddrb));
            default:
                return _crb;
        }
    }

    public void Write(int register, byte value)
    {
        switch (register & 0x03)
        {
            case 0:
                if ((_cra & 0x04) == 0) _ddra = value; else _ora = value;
                break;
            case 1:
                _cra = (byte)((value & 0x3F) | (_cra & 0xC0));
                break;
            case 2:
                if ((_crb & 0x04) == 0) _ddrb = value; else _orb = value;
                break;
            default:
                _crb = (byte)((value & 0x3F) | (_crb & 0xC0));
                break;
        }
    }

    /// <summary>True while either CA1 or CB1 has latched an interrupt that hasn't been
    /// cleared yet (i.e. the real IRQA/IRQB outputs, wire-ORed together as on the PET board).</summary>
    public bool IrqAsserted => (_cra & 0x80) != 0 || (_crb & 0x80) != 0;

    /// <summary>Simulates a transition on the CA1 input line; sets the interrupt flag on the
    /// edge selected by control-register bit 1 (0 = falling, 1 = rising).</summary>
    public void SetCa1(bool level)
    {
        bool risingEdgeWanted = (_cra & 0x02) != 0;
        if (level != _ca1 && level == risingEdgeWanted) _cra |= 0x80;
        _ca1 = level;
    }

    public void SetCb1(bool level)
    {
        bool risingEdgeWanted = (_crb & 0x02) != 0;
        if (level != _cb1 && level == risingEdgeWanted) _crb |= 0x80;
        _cb1 = level;
    }
}
