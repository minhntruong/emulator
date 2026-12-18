using Claude6502;

namespace BenEater_01;

/// <summary>What the computer and its window need from a processor. The bus values are those of the cycle that has just ended.</summary>
public interface IProcessor
{
    string Name { get; }
    ushort Address { get; }
    bool IsWrite { get; }

    /// <summary>What the processor writes, or the wired-in byte it reads.</summary>
    byte Data { get; }
    bool IsAtInstructionBoundary { get; }

    /// <summary>Runs one clock cycle. With <paramref name="reset"/> it is the first of the reset sequence.</summary>
    void Tick(bool reset);
}

/// <summary>The Arlet core, the default.</summary>
public sealed class ArletProcessor : IProcessor
{
    private readonly Arlet.Cpu6502.Cpu _cpu = new();

    public string Name => "Arlet 6502";
    public ushort Address => _cpu.AB;
    public bool IsWrite => _cpu.WE;
    public byte Data => _cpu.WE ? _cpu.DO : Computer.DataInput;
    public bool IsAtInstructionBoundary => _cpu.IsAtInstructionBoundary;

    public void Tick(bool reset) => _cpu.Tick(Computer.DataInput, irq: false, nmi: false, rdy: true, reset: reset);
}

/// <summary>The 65C02 of the Claude6502 project. It is its own bus, so it sees each cycle's access.</summary>
public sealed class Claude65C02Processor : IProcessor, IBus
{
    private readonly Wdc65C02 _cpu;

    public Claude65C02Processor() => _cpu = new Wdc65C02(this);

    public string Name => "Claude 65C02";
    public ushort Address { get; private set; }
    public bool IsWrite { get; private set; }
    public byte Data { get; private set; }
    public bool IsAtInstructionBoundary => _cpu.AtInstructionBoundary;

    public void Tick(bool reset)
    {
        if (reset) _cpu.Reset();
        _cpu.Tick();
    }

    byte IBus.Read(ushort address)
    {
        (Address, IsWrite, Data) = (address, false, Computer.DataInput);
        return Data;
    }

    void IBus.Write(ushort address, byte value) => (Address, IsWrite, Data) = (address, true, value);
}
