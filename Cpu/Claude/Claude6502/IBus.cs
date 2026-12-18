namespace Claude6502;

/// <summary>
/// What the processor is connected to. Every clock cycle makes one call (except a write
/// cycle held off by RDY), so devices can also use these calls to keep time with the processor.
/// </summary>
public interface IBus
{
    byte Read(ushort address);
    void Write(ushort address, byte value);
}
