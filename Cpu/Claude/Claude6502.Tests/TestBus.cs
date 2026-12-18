[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Claude6502.Tests;

internal readonly record struct Access(char Kind, ushort Address, byte Value)
{
    public override string ToString() => $"{Kind}{Address:X4}={Value:X2}";

    public static Access R(int address, int value) => new('R', (ushort)address, (byte)value);
    public static Access W(int address, int value) => new('W', (ushort)address, (byte)value);
}

/// <summary>64 KB of RAM that logs every access. It serves both this CPU and the reference core.</summary>
internal sealed class TestBus : IBus, Nmos6502.IBus
{
    public byte[] Memory { get; } = new byte[0x10000];
    public List<Access> Log { get; } = [];

    /// <summary>Called during each cycle with the number of cycles logged so far, this one included.</summary>
    public Action<int>? OnCycle { get; set; }

    public byte this[int address]
    {
        get => Memory[address];
        set => Memory[address] = value;
    }

    public void Load(int address, params byte[] data) => data.CopyTo(Memory, address);

    public byte Read(ushort address)
    {
        Log.Add(new Access('R', address, Memory[address]));
        OnCycle?.Invoke(Log.Count);
        return Memory[address];
    }

    public void Write(ushort address, byte value)
    {
        Log.Add(new Access('W', address, value));
        OnCycle?.Invoke(Log.Count);
        Memory[address] = value;
    }

    /// <summary>Steps the CPU once and checks the bus accesses it makes.</summary>
    public void AssertStep(CpuBase cpu, params Access[] expected)
    {
        Log.Clear();
        int cycles = cpu.Step();
        Assert.AreEqual(string.Join(' ', expected), string.Join(' ', Log));
        Assert.AreEqual(expected.Length, cycles);
    }
}
