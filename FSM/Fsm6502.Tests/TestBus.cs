[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Fsm6502.Tests;

internal readonly record struct Access(char Kind, ushort Address, byte Value)
{
    public override string ToString() => $"{Kind}{Address:X4}={Value:X2}";
}

// 64 KB of RAM that logs every access. It serves both this CPU and the reference core.
internal sealed class TestBus : IBus, Nmos6502.IBus
{
    public byte[] Memory { get; } = new byte[0x10000];
    public List<Access> Log { get; } = [];

    // Called during each cycle with the number of cycles logged so far, this one included.
    public Action<int>? OnCycle { get; set; }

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
}
