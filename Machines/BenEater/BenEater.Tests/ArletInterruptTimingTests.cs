using Arlet.Cpu6502;

namespace BenEater.Tests;

/// <summary>
/// The exact cycle at which an interrupt still counts (https://www.nesdev.org/wiki/CPU_interrupts).
/// Cycles are numbered from 1, the first opcode fetch after the reset. "From cycle n" means that
/// the line is active at the start of cycle n, which is the end of cycle n - 1.
/// </summary>
[TestClass]
public class ArletInterruptTimingTests
{
    private const int Never = int.MaxValue;
    private const byte Nop = 0xEA, Brk = 0x00, Cli = 0x58;

    /// <summary>One interrupt or BRK sequence: the pushed PC and P, and the vector it used.</summary>
    private readonly record struct Taken(int PC, byte P, ushort Vector);

    /// <summary>Runs a program in a memory full of NOPs and returns the interrupts and BRKs it took.</summary>
    private static List<Taken> Run(byte[] program, int irqFrom = Never, int nmiFrom = Never,
                                   bool nmos = true, int origin = 0x8000, bool stalls = false)
    {
        var memory = new byte[0x10000];
        Array.Fill(memory, Nop);
        new byte[] { 0x00, 0xA0, (byte)origin, (byte)(origin >> 8), 0x00, 0x90 }.CopyTo(memory, 0xFFFA);
        program.CopyTo(memory, origin);

        var cpu = new Cpu { NmosBehavior = nmos };
        var writes = new List<byte>();
        var taken = new List<Taken>();
        byte di = 0;
        for (int cycle = -6; cycle <= 40; cycle++)   // -6 to 0 is the reset
        {
            bool irq = cycle >= irqFrom, nmi = cycle >= nmiFrom;
            if (stalls && cycle > 0)
                cpu.Tick(di, irq, nmi, rdy: false, reset: false);
            cpu.Tick(di, irq, nmi, rdy: true, reset: cycle == -6);

            if (cpu.WE)
            {
                memory[cpu.AB] = di = cpu.DO;
                writes.Add(di);
                continue;
            }
            di = memory[cpu.AB];
            if (cycle > 0 && cpu.AB is 0xFFFA or 0xFFFE)
                taken.Add(new Taken(writes[^3] << 8 | writes[^2], writes[^1], cpu.AB));
        }
        return taken;
    }

    // CLI and NOP take cycles 1-4, so the instruction under test starts in cycle 5.
    [TestMethod]
    [DataRow("NOP", new byte[] { 0xEA }, 2, 0x8003)]
    [DataRow("LDA #", new byte[] { 0xA9, 0x01 }, 2, 0x8004)]
    [DataRow("LDA zp", new byte[] { 0xA5, 0x10 }, 3, 0x8004)]
    [DataRow("PHA", new byte[] { 0x48 }, 3, 0x8003)]
    [DataRow("JMP", new byte[] { 0x4C, 0x40, 0x80 }, 3, 0x8040)]
    [DataRow("INC abs", new byte[] { 0xEE, 0x00, 0x03 }, 6, 0x8005)]
    [DataRow("INC abs,X", new byte[] { 0xFE, 0x00, 0x03 }, 7, 0x8005)]
    [DataRow("BEQ, not taken", new byte[] { 0xF0, 0x10 }, 2, 0x8004)]
    public void AnInterrupt_CountsUpToTheStartOfTheLastCycle(string what, byte[] instruction, int cycles, int next)
    {
        byte[] program = [Cli, Nop, .. instruction];
        int last = 4 + cycles;
        foreach (bool stalls in new[] { false, true })
        {
            Assert.AreEqual(next, Run(program, irqFrom: last, stalls: stalls)[0].PC, $"{what}: IRQ in time");
            Assert.AreEqual(next + 1, Run(program, irqFrom: last + 1, stalls: stalls)[0].PC, $"{what}: IRQ too late");
            Assert.AreEqual(next, Run(program, nmiFrom: last, stalls: stalls)[0].PC, $"{what}: NMI in time");
            Assert.AreEqual(next + 1, Run(program, nmiFrom: last + 1, stalls: stalls)[0].PC, $"{what}: NMI too late");
        }
    }

    [TestMethod]
    [DataRow(true, 6)]    // NMOS: no poll in the last cycle, so the second one decides
    [DataRow(false, 7)]
    public void ATakenBranchOnItsPage_PollsOneCycleEarlier_OnNmos(bool nmos, int lastChance)
    {
        byte[] program = [Cli, Nop, 0xD0, 0x10];   // BNE, cycles 5-7, to $8014
        Assert.AreEqual(0x8014, Run(program, irqFrom: lastChance, nmos: nmos)[0].PC);
        Assert.AreEqual(0x8015, Run(program, irqFrom: lastChance + 1, nmos: nmos)[0].PC);
        Assert.AreEqual(0x8014, Run(program, nmiFrom: lastChance, nmos: nmos)[0].PC);
        Assert.AreEqual(0x8015, Run(program, nmiFrom: lastChance + 1, nmos: nmos)[0].PC);
    }

    [TestMethod]
    public void ATakenBranchToAnotherPage_PollsInItsLastCycle()
    {
        byte[] program = [Cli, Nop, 0xD0, 0x10];   // BNE at $80FA, cycles 5-8, to $810C
        Assert.AreEqual(0x810C, Run(program, irqFrom: 8, origin: 0x80F8)[0].PC);
        Assert.AreEqual(0x810D, Run(program, irqFrom: 9, origin: 0x80F8)[0].PC);
    }

    /// <summary>NOP in cycles 1-2, BRK in 3-9, and an NMI that arrives in each of them.</summary>
    [TestMethod]
    public void AnNmiAroundABrk_ComesBeforeIt_TakesItsVector_OrWaitsForTheHandler()
    {
        for (int nmi = 1; nmi <= 11; nmi++)
        {
            var taken = Run([Nop, Brk], nmiFrom: nmi);
            string when = $"NMI from cycle {nmi}";

            if (nmi <= 2)        // in time for the NOP: BRK does not start
            {
                Assert.AreEqual((0x8001, (ushort)0xFFFA), (taken[0].PC, taken[0].Vector), when);
                Assert.AreEqual(0, taken[0].P & 0x10, when);
            }
            else if (nmi <= 7)   // up to the end of BRK's fourth cycle: it takes the vector, and B is still set
            {
                Assert.HasCount(1, taken, when);
                Assert.AreEqual((0x8003, (ushort)0xFFFA), (taken[0].PC, taken[0].Vector), when);
                Assert.AreEqual(0x10, taken[0].P & 0x10, when);
            }
            else                 // later: BRK's handler runs one instruction first
            {
                Assert.HasCount(2, taken, when);
                Assert.AreEqual((0x8003, (ushort)0xFFFE), (taken[0].PC, taken[0].Vector), when);
                Assert.AreEqual((0x9001, (ushort)0xFFFA), (taken[1].PC, taken[1].Vector), when);
            }
        }
    }
}
