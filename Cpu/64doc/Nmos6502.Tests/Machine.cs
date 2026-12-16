using Nmos6502;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Nmos6502.Tests;

/// <summary>A CPU on 64 KB of RAM with a bus recorder, for tests.</summary>
internal sealed class Machine
{
    public Ram Ram { get; } = new();
    public RecordingBus Bus { get; }
    public Cpu Cpu { get; }

    public Machine(ushort origin = 0x0200, params byte[] program)
    {
        Bus = new RecordingBus(Ram);
        Cpu = new Cpu(Bus) { PC = origin, S = 0xFD };
        Ram.Load(origin, program);
    }

    public byte this[int address]
    {
        get => Ram.Memory[address];
        set => Ram.Memory[address] = value;
    }

    /// <summary>Runs one instruction and returns the bus cycles it made.</summary>
    public List<BusCycle> Step()
    {
        Bus.Log.Clear();
        Cpu.Step();
        return [.. Bus.Log];
    }

    public static BusCycle R(int address, int value) => new((ushort)address, (byte)value, BusAccess.Read);
    public static BusCycle W(int address, int value) => new((ushort)address, (byte)value, BusAccess.Write);
}
