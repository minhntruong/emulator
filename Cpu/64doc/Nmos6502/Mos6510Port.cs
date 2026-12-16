namespace Nmos6502;

/// <summary>
/// The 6510's built-in I/O port, as 64doc describes it: $00 is the data direction
/// register (1 = output), $01 is the port register. On the C64 the six lines are
/// P0 LORAM, P1 HIRAM, P2 CHAREN, P3 cassette write, P4 cassette sense (input,
/// 0 = PLAY pressed) and P5 cassette motor (0 = motor spins). Reset makes every line
/// an input. Inputs are pulled high, so the ROMs are switched in after a reset.
/// Every other address goes to the wrapped bus.
/// </summary>
/// <remarks>
/// Simplification: writes to $00/$01 are also passed through to the RAM below.
/// On a real C64 that RAM receives whatever the VIC-II left on the data bus.
/// </remarks>
public sealed class Mos6510Port(IBus inner) : IBus
{
    /// <summary>$00: data direction register. A 1 bit makes that line an output.</summary>
    public byte Direction { get; set; }

    /// <summary>$01: the value written to the port register.</summary>
    public byte Output { get; set; }

    /// <summary>Levels driven onto the lines from outside. Lines nobody drives are pulled high.</summary>
    public byte ExternalInputs { get; set; } = 0xFF;

    /// <summary>The level on each pin: output lines drive <see cref="Output"/>, input lines read the outside.</summary>
    public byte Pins => (byte)((Output & Direction) | (ExternalInputs & ~Direction));

    public bool LoRam => (Pins & 0x01) != 0;
    public bool HiRam => (Pins & 0x02) != 0;
    public bool CharEn => (Pins & 0x04) != 0;

    /// <summary>Raised when a write may have changed the pins (and with them the memory map).</summary>
    public event Action<Mos6510Port>? PinsChanged;

    public void Reset() { Direction = 0; Output = 0; PinsChanged?.Invoke(this); }

    public byte Read(ushort address) => address switch
    {
        0x0000 => Direction,
        0x0001 => Pins,
        _ => inner.Read(address),
    };

    public void Write(ushort address, byte value)
    {
        switch (address)
        {
            case 0x0000: Direction = value; PinsChanged?.Invoke(this); break;
            case 0x0001: Output = value; PinsChanged?.Invoke(this); break;
        }
        inner.Write(address, value);
    }
}
