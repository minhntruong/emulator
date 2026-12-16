namespace PetEmulator;

/// <summary>
/// A minimal MOS 6522 VIA (Versatile Interface Adapter): enough of the two timers and the
/// interrupt flag/enable registers for the PET Kernal's delay and keyboard-debounce loops
/// to make progress instead of spinning forever. Ports, the shift register and the
/// peripheral control register are just read/write storage with no real device behind them.
/// </summary>
internal sealed class Via
{
    private byte _ora, _orb, _ddra, _ddrb, _acr, _pcr, _ier;
    private byte _ifr;
    private ushort _t1Counter, _t1Latch;
    private ushort _t2Counter, _t2LatchLow;

    public byte PortAInput { get; set; } = 0xFF;
    public byte PortBInput { get; set; } = 0xFF;

    /// <summary>True while the VIA's IRQ output is asserted (any enabled flag in IFR is set).</summary>
    public bool IrqAsserted => (_ifr & _ier & 0x7F) != 0;

    /// <summary>Advances both timers by one clock; call once per bus cycle.</summary>
    public void Tick()
    {
        if (_t1Counter == 0)
        {
            _ifr |= 0x40; // T1 interrupt flag
            _t1Counter = (_acr & 0x40) != 0 ? _t1Latch : (ushort)0xFFFF; // free-run reload or just keep wrapping
        }
        else
        {
            _t1Counter--;
        }

        if (_t2Counter == 0)
        {
            _ifr |= 0x20; // T2 interrupt flag
            _t2Counter = 0xFFFF; // one-shot: keeps wrapping until reloaded by a write
        }
        else
        {
            _t2Counter--;
        }
    }

    public byte Read(int register)
    {
        switch (register & 0x0F)
        {
            case 0: return (byte)((_orb & _ddrb) | (PortBInput & ~_ddrb));
            case 1: return (byte)((_ora & _ddra) | (PortAInput & ~_ddra));
            case 2: return _ddrb;
            case 3: return _ddra;
            case 4: _ifr &= 0xBF; return (byte)_t1Counter;
            case 5: return (byte)(_t1Counter >> 8);
            case 6: return (byte)_t1Latch;
            case 7: return (byte)(_t1Latch >> 8);
            case 8: _ifr &= 0xDF; return (byte)_t2Counter;
            case 9: return (byte)(_t2Counter >> 8);
            case 10: return 0xFF; // shift register: unimplemented, idle high
            case 11: return _acr;
            case 12: return _pcr;
            case 13: return (byte)(_ifr | ((_ifr & _ier & 0x7F) != 0 ? 0x80 : 0));
            case 14: return (byte)(_ier | 0x80);
            default: return (byte)((_ora & _ddra) | (PortAInput & ~_ddra));
        }
    }

    public void Write(int register, byte value)
    {
        switch (register & 0x0F)
        {
            case 0: _orb = value; break;
            case 1: _ora = value; break;
            case 2: _ddrb = value; break;
            case 3: _ddra = value; break;
            case 4: _t1Latch = (ushort)((_t1Latch & 0xFF00) | value); break;
            case 5:
                _t1Latch = (ushort)((_t1Latch & 0x00FF) | (value << 8));
                _t1Counter = _t1Latch;
                _ifr &= 0xBF;
                break;
            case 6: _t1Latch = (ushort)((_t1Latch & 0xFF00) | value); break;
            case 7: _t1Latch = (ushort)((_t1Latch & 0x00FF) | (value << 8)); _ifr &= 0xBF; break;
            case 8: _t2LatchLow = value; break;
            case 9:
                _t2Counter = (ushort)((value << 8) | _t2LatchLow);
                _ifr &= 0xDF;
                break;
            case 10: break; // shift register: unimplemented
            case 11: _acr = value; break;
            case 12: _pcr = value; break;
            case 13: _ifr &= (byte)~(value & 0x7F); break; // write-1-to-clear
            case 14:
                if ((value & 0x80) != 0) _ier |= (byte)(value & 0x7F);
                else _ier &= (byte)~(value & 0x7F);
                break;
            default: _ora = value; break;
        }
    }
}
