namespace Nmos6502;

/// <summary>
/// The processor's view of the outside world. The NMOS 6502 makes exactly one
/// bus access per clock cycle, so every call to <see cref="Read"/> or
/// <see cref="Write"/> is one cycle. Devices that need to run in step with the
/// processor (timers, video chips) can advance themselves here.
/// </summary>
public interface IBus
{
    byte Read(ushort address);
    void Write(ushort address, byte value);
}

/// <summary>64 KB of plain RAM.</summary>
public sealed class Ram : IBus
{
    public byte[] Memory { get; } = new byte[0x10000];

    public byte Read(ushort address) => Memory[address];
    public void Write(ushort address, byte value) => Memory[address] = value;

    public void Load(ushort address, ReadOnlySpan<byte> data) =>
        data.CopyTo(Memory.AsSpan(address, Math.Min(data.Length, 0x10000 - address)));
}

public enum BusAccess : byte { Read, Write }

public readonly record struct BusCycle(ushort Address, byte Value, BusAccess Access)
{
    public override string ToString() =>
        $"{Address:X4} {(Access == BusAccess.Read ? 'R' : 'W')} {Value:X2}";
}

/// <summary>Passes every access through to another bus and records it, cycle by cycle.</summary>
public sealed class RecordingBus(IBus inner) : IBus
{
    public List<BusCycle> Log { get; } = [];
    public bool Enabled { get; set; } = true;

    public byte Read(ushort address)
    {
        byte value = inner.Read(address);
        if (Enabled) Log.Add(new BusCycle(address, value, BusAccess.Read));
        return value;
    }

    public void Write(ushort address, byte value)
    {
        if (Enabled) Log.Add(new BusCycle(address, value, BusAccess.Write));
        inner.Write(address, value);
    }
}
