namespace Fsm6502;

// What the processor is connected to. Every clock cycle makes exactly one call, so devices can
// also use these calls to keep time with the processor.
public interface IBus
{
    byte Read(ushort address);
    void Write(ushort address, byte value);
}

// What the processor puts on its address, R/W and data pins in one cycle. Data is meaningful only for writes.
public readonly record struct BusCycle(ushort Address, bool IsWrite, byte Data)
{
    public static BusCycle Read(int address) => new((ushort)address, false, 0);
    public static BusCycle Write(int address, byte data) => new((ushort)address, true, data);
}
