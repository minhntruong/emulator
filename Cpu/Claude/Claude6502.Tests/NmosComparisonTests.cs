using Reference = Nmos6502.Cpu;

namespace Claude6502.Tests;

/// <summary>
/// Runs random instructions on these CPUs and on the Nmos6502 core, and compares registers and
/// every bus cycle. Memory is shared history: both sides must write the same bytes to keep agreeing.
/// </summary>
[TestClass]
public sealed class NmosComparisonTests
{
    private const int CasesPerOpcode = 1000;

    [TestMethod]
    public void Mos6502MatchesTheReferenceForEveryOpcode() =>
        Compare(bus => new Mos6502(bus), instructions: 1, interrupts: false);

    [TestMethod]
    public void Mos6502MatchesTheReferenceWithInterruptsAtRandomCycles() =>
        Compare(bus => new Mos6502(bus), instructions: 4, interrupts: true);

    /// <summary>For arithmetic the 2A03 runs with D set and must do what the reference does with D clear.</summary>
    [TestMethod]
    public void Ricoh2A03MatchesTheReferenceWithoutDecimalMode() =>
        Compare(bus => new Ricoh2A03(bus), instructions: 1, interrupts: false, ignoresDecimal: true);

    private static bool IsArithmetic(int opcode) =>
        (opcode & 0x63) is 0x61 or 0x63 // ADC, SBC, RRA, ISB and the immediates ARR and $EB
        && (opcode & 0x60) == 0x60;

    private static void Compare(Func<IBus, NmosCpu> create, int instructions, bool interrupts, bool ignoresDecimal = false)
    {
        var random = new Random(6502);
        var bus = new TestBus();
        var referenceBus = new TestBus();
        random.NextBytes(bus.Memory);
        bus.Memory.CopyTo(referenceBus.Memory, 0);

        for (int opcode = 0; opcode < 256; opcode++)
        {
            for (int i = 0; i < CasesPerOpcode; i++)
            {
                ushort pc = (ushort)random.Next(0x10000);
                bus[pc] = referenceBus[pc] = (byte)opcode;
                byte a = (byte)random.Next(256), x = (byte)random.Next(256), y = (byte)random.Next(256);
                byte s = (byte)random.Next(256), p = (byte)random.Next(256);
                bool dropDecimal = ignoresDecimal && IsArithmetic(opcode);
                if (dropDecimal) p |= 0x08;

                var cpu = create(bus);
                cpu.PC = pc; cpu.A = a; cpu.X = x; cpu.Y = y; cpu.S = s; cpu.P = p;
                var reference = new Reference(referenceBus) { PC = pc, A = a, X = x, Y = y, S = s, P = p };
                if (dropDecimal) reference.D = false;
                reference.LxaMagic = cpu.LxaMagic;
                reference.AneMagic = cpu.AneMagic;

                if (interrupts)
                {
                    int irqCycle = random.Next(1, 16), nmiCycle = random.Next(1, 40);
                    bus.OnCycle = n => { if (n == irqCycle) cpu.IrqLine = true; if (n == nmiCycle) cpu.NmiLine = true; };
                    referenceBus.OnCycle = n =>
                    {
                        if (n == irqCycle) reference.IrqLine = true;
                        if (n == nmiCycle) reference.NmiLine = true;
                    };
                }

                bus.Log.Clear();
                referenceBus.Log.Clear();
                for (int n = 0; n < instructions; n++) reference.Step();
                for (int n = 0; n < referenceBus.Log.Count; n++) cpu.Tick();

                string context = $"opcode {opcode:X2}, case {i}, A={a:X2} X={x:X2} Y={y:X2} S={s:X2} P={p:X2}";
                if (!bus.Log.SequenceEqual(referenceBus.Log))
                    Assert.Fail($"{context}\nexpected {string.Join(' ', referenceBus.Log)}\nactual   {string.Join(' ', bus.Log)}");

                if (dropDecimal) reference.D = true;
                Assert.AreEqual(Describe(reference.PC, reference.A, reference.X, reference.Y, reference.S, reference.P, reference.Jammed),
                                Describe(cpu.PC, cpu.A, cpu.X, cpu.Y, cpu.S, cpu.P, cpu.Halted), context);
                Assert.IsTrue(cpu.AtInstructionBoundary || cpu.Halted, context);
            }
        }
        CollectionAssert.AreEqual(referenceBus.Memory, bus.Memory);
    }

    private static string Describe(ushort pc, byte a, byte x, byte y, byte s, byte p, bool halted) =>
        $"PC={pc:X4} A={a:X2} X={x:X2} Y={y:X2} S={s:X2} P={p:X2} halted={halted}";
}
