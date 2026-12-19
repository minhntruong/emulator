namespace NesRef.Core;

[Flags]
public enum Buttons : byte
{
    None = 0,
    A = 0x01,
    B = 0x02,
    Select = 0x04,
    Start = 0x08,
    Up = 0x10,
    Down = 0x20,
    Left = 0x40,
    Right = 0x80,
}

// Standard controller: an 8-bit parallel-in/serial-out shift register.
public sealed class Controller
{
    public Buttons State;

    byte _shift;
    bool _strobe;

    public void Write(byte v)
    {
        _strobe = (v & 1) != 0;
        if (_strobe)
            _shift = (byte)State;
    }

    public byte Read()
    {
        if (_strobe)
            return (byte)((byte)State & 1);

        byte bit = (byte)(_shift & 1);
        _shift = (byte)(_shift >> 1 | 0x80);
        return bit;
    }
}
