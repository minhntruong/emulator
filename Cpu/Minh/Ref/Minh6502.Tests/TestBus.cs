[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Minh6502.Tests;

internal readonly record struct Access(char Kind, ushort Address, byte Value)
{
    public override string ToString() => $"{Kind}{Address:X4}={Value:X2}";
}

// 64 KB of RAM. The CPU's pins act on it when Tick is called.
internal class RamBus : IBus
{
    public byte[] Memory { get; } = new byte[0x10000];

    public byte Data { get; set; }
    public ushort Address { get; set; }
    public bool IsWrite { get; set; }

    public virtual void Tick()
    {
        if (IsWrite) Memory[Address] = Data;
        else Data = Memory[Address];
    }
}

// RAM that logs every access. It serves both this CPU and the reference core.
internal sealed class TestBus : RamBus, Nmos6502.IBus
{
    public List<Access> Log { get; } = [];

    // Called during each cycle with the number of cycles logged so far, this one included.
    public Action<int>? OnCycle { get; set; }

    public override void Tick()
    {
        base.Tick();
        Log.Add(new Access(IsWrite ? 'W' : 'R', Address, Data));
        OnCycle?.Invoke(Log.Count);
    }

    public byte Read(ushort address)
    {
        (Address, IsWrite) = (address, false);
        Tick();
        return Data;
    }

    public void Write(ushort address, byte value)
    {
        (Address, IsWrite, Data) = (address, true, value);
        Tick();
    }
}
