using Arlet.Cpu6502;

namespace BenEater.Tests;

/// <summary>The Arlet core's reset, which follows the W65C02S rather than cpu.v.</summary>
[TestClass]
public class ArletResetTests
{
    private readonly Cpu _cpu = new();
    private readonly byte[] _mem = new byte[0x10000];
    private readonly List<(ushort Address, bool Write)> _trace = new();
    private byte _di;

    public ArletResetTests()
    {
        _mem[0xFFFC] = 0x00;
        _mem[0xFFFD] = 0x90;
        _mem[0x9000] = 0xF8;                                      // SED
        _mem[0x9001] = 0x4C; _mem[0x9002] = 0x01; _mem[0x9003] = 0x90; // JMP $9001
    }

    private void Tick(bool reset = false)
    {
        _cpu.Tick(_di, irq: false, nmi: false, rdy: true, reset: reset);
        _trace.Add((_cpu.AB, _cpu.WE));
        _di = _mem[_cpu.AB];
        if (_cpu.WE) _mem[_cpu.AB] = _cpu.DO;
    }

    [TestMethod]
    public void Reset_IsSevenCyclesOfReads_ThenTheOpcodeFetch()
    {
        Tick(reset: true);
        Tick(reset: true);                  // held for a while: every held clock is RST0
        byte s0 = _cpu.S;
        _trace.Clear();

        Tick(reset: true);                  // the last held clock: cycle 1
        for (int i = 0; i < 7; i++) Tick(); // cycles 2-7, then the opcode fetch

        Assert.IsTrue(_trace.TrueForAll(t => !t.Write), "a reset writes nothing");
        CollectionAssert.AreEqual(
            new ushort[]
            {
                0x0000, 0x0000,                                         // dummy reads at PC
                (ushort)(0x100 | s0),                                   // the stack cycles read
                (ushort)(0x100 | (byte)(s0 - 1)),
                (ushort)(0x100 | (byte)(s0 - 2)),
                0xFFFC, 0xFFFD,                                         // the vector
                0x9000,                                                 // cycle 8: the first opcode
            },
            _trace.ConvertAll(t => t.Address).ToArray());
        Assert.AreEqual((byte)(s0 - 3), _cpu.S, "S drops by 3");
        Assert.IsTrue(_cpu.I);
    }

    [TestMethod]
    public void Reset_ClearsD_LikeAW65C02S()
    {
        Tick(reset: true);
        for (int i = 0; i < 20; i++) Tick(); // runs SED, then loops
        Assert.IsTrue(_cpu.D, "SED ran");

        Tick(reset: true);
        for (int i = 0; i < 6; i++) Tick();  // RST1 .. JMP0: the reset is done
        Assert.IsFalse(_cpu.D, "a W65C02S clears D on reset");
        Assert.IsTrue(_cpu.I);
    }

    [TestMethod]
    public void HoldingReset_WritesNothing()
    {
        for (int i = 0; i < 10; i++) Tick(reset: true);
        Assert.IsTrue(_trace.TrueForAll(t => !t.Write));
    }
}
