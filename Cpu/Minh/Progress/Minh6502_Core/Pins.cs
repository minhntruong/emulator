namespace Minh6502_Core;

public class Pins
{
    public ushort Address { get; set; }

    // Nothing is connected yet, so every read returns NOP
    public byte Data => 0xEA;
}
