using Arlet.Cpu6502;

namespace BenEater.Tests;

/// <summary>PHA and PHP on the bus: the opcode, the byte after it (not used), and the write to the stack.</summary>
[TestClass]
public class ArletPushTests
{
    private const byte Pha = 0x48, Php = 0x08;

    /// <summary>One bus cycle. Data is what is written, or 0 for a read.</summary>
    private readonly record struct Bus(int Address, bool Write = false, byte Data = 0);

    /// <summary>
    /// Runs LDX #s, TXS (cycles 1-4) and then the program, and returns the bus from cycle 5 on.
    /// </summary>
    private static (List<Bus> Trace, Cpu Cpu) Run(byte[] program, int cycles, byte s = 0xFD,
                                                  int origin = 0x8000, bool nmos = true, bool stalls = false)
    {
        var memory = new byte[0x10000];
        Array.Fill(memory, (byte)0xEA);
        new byte[] { (byte)origin, (byte)(origin >> 8) }.CopyTo(memory, 0xFFFC);
        new byte[] { 0xA2, s, 0x9A }.CopyTo(memory, origin);
        program.CopyTo(memory, origin + 3);

        var cpu = new Cpu { NmosBehavior = nmos };
        var trace = new List<Bus>();
        byte di = 0;
        for (int cycle = -6; cycle <= 4 + cycles; cycle++)   // -6 to 0 is the reset
        {
            if (stalls && cycle > 0)
                cpu.Tick(di, irq: false, nmi: false, rdy: false, reset: false);
            cpu.Tick(di, irq: false, nmi: false, rdy: true, reset: cycle == -6);

            if (cpu.WE) memory[cpu.AB] = cpu.DO;
            di = memory[cpu.AB];
            if (cycle > 4)
                trace.Add(new Bus(cpu.AB, cpu.WE, cpu.WE ? cpu.DO : (byte)0));
        }
        return (trace, cpu);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void APush_WritesInItsThirdCycle_ThenFetchesTheNextOpcode(bool nmos, bool stalls)
    {
        // LDA #$42, PHA, PHP, NOP
        var (trace, cpu) = Run([0xA9, 0x42, Pha, Php, 0xEA], 11, nmos: nmos, stalls: stalls);
        Bus[] expected =
        [
            new(0x8003), new(0x8004),
            new(0x8005), new(0x8006), new(0x01FD, true, 0x42),
            new(0x8006), new(0x8007), new(0x01FC, true, 0x34),   // I, bit 5 and B
            new(0x8007), new(0x8008), new(0x8008),
        ];
        CollectionAssert.AreEqual(expected, trace);
        Assert.AreEqual(0xFB, cpu.S);
    }

    /// <summary>The results of the instruction before are written while the push is decoded.</summary>
    [TestMethod]
    public void APush_SeesTheResultsOfTheInstructionBefore()
    {
        // LDA #$7F, CLC, ADC #$01, PHP, ASL A, PHA, PHP
        var (trace, _) = Run([0xA9, 0x7F, 0x18, 0x69, 0x01, Php, 0x0A, Pha, Php], 17);
        var pushed = trace.Where(b => b.Write).ToArray();
        CollectionAssert.AreEqual(new Bus[]
        {
            new(0x01FD, true, 0xF4),   // $7F + 1 = $80: N and V
            new(0x01FC, true, 0x00),   // $80 << 1 = 0
            new(0x01FB, true, 0x77),   // V stays, Z and C are set
        }, pushed);
    }

    [TestMethod]
    public void TheStackPointer_Wraps()
    {
        var (trace, cpu) = Run([Pha, Pha], 8, s: 0x00);
        CollectionAssert.AreEqual(new[] { 0x0100, 0x01FF }, trace.Where(b => b.Write).Select(b => b.Address).ToArray());
        Assert.AreEqual(0xFE, cpu.S);
    }

    /// <summary>The next opcode is read after the write, so a push can change it.</summary>
    [TestMethod]
    public void APush_OverTheNextOpcode_IsWhatRuns()
    {
        // $0143: LDA #$E8 (INX), PHA; the push goes to $0146, where a NOP is
        var (_, cpu) = Run([0xA9, 0xE8, Pha, 0xEA], 9, s: 0x46, origin: 0x0140);
        Assert.AreEqual(0x47, cpu.X);
    }
}
