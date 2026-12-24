using Reference = Nmos6502.Cpu;

namespace Fsm6502.Tests;

[TestClass]
public sealed class CpuTests
{
    private const int CasesPerOpcode = 1000;

    [TestMethod]
    public void EveryOpcodeMatchesTheReferenceCycleByCycle() => CompareWithReference(instructions: 1, interrupts: false);

    [TestMethod]
    public void InterruptsAtRandomCyclesMatchTheReference()
    {
        var visited = CompareWithReference(instructions: 4, interrupts: true);

        // Nothing in the state machine is dead, or untested. Reset has its own test.
        var missed = Enum.GetValues<State>().Where(s => !visited.Contains(s) && !s.ToString().StartsWith("Reset"));
        Assert.AreEqual("", string.Join(' ', missed));
    }

    // Runs random instructions on both cores and compares the registers and every bus cycle.
    // Memory is shared history: both sides must write the same bytes to keep agreeing.
    private static HashSet<State> CompareWithReference(int instructions, bool interrupts)
    {
        var visited = new HashSet<State>();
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
                bus.Memory[pc] = referenceBus.Memory[pc] = (byte)opcode;
                byte a = (byte)random.Next(256), x = (byte)random.Next(256), y = (byte)random.Next(256);
                byte s = (byte)random.Next(256), p = (byte)random.Next(256);

                var cpu = new Cpu(bus) { PC = pc, A = a, X = x, Y = y, S = s, P = p };
                var reference = new Reference(referenceBus) { PC = pc, A = a, X = x, Y = y, S = s, P = p };

                if (interrupts)
                {
                    int irqCycle = random.Next(1, 16), nmiCycle = random.Next(1, 40);
                    bus.OnCycle = n =>
                    {
                        if (n == irqCycle) cpu.IrqLine = true;
                        if (n == nmiCycle) cpu.NmiLine = true;
                    };
                    referenceBus.OnCycle = n =>
                    {
                        if (n == irqCycle) reference.IrqLine = true;
                        if (n == nmiCycle) reference.NmiLine = true;
                    };
                }

                bus.Log.Clear();
                referenceBus.Log.Clear();
                for (int n = 0; n < instructions; n++) reference.Step();
                for (int n = 0; n < referenceBus.Log.Count; n++)
                {
                    visited.Add(cpu.State);
                    cpu.Tick();
                }
                visited.Add(cpu.State);

                string context = $"opcode {opcode:X2}, case {i}, A={a:X2} X={x:X2} Y={y:X2} S={s:X2} P={p:X2}";
                if (!bus.Log.SequenceEqual(referenceBus.Log))
                    Assert.Fail($"{context}\nexpected {string.Join(' ', referenceBus.Log)}\nactual   {string.Join(' ', bus.Log)}");
                Assert.AreEqual(Describe(reference), Describe(cpu), context);
                Assert.IsTrue(cpu.AtInstructionBoundary || cpu.State == State.Jammed, context);
            }
        }
        CollectionAssert.AreEqual(referenceBus.Memory, bus.Memory);
        return visited;
    }

    [TestMethod]
    public void ResetMatchesTheReferenceAndEndsAJam()
    {
        var bus = new TestBus();
        var referenceBus = new TestBus();
        new Random(6502).NextBytes(bus.Memory);
        bus.Memory[0x0200] = 0x02; // JAM
        bus.Memory.CopyTo(referenceBus.Memory, 0);
        var cpu = new Cpu(bus) { PC = 0x0200, S = 0x01, D = true };
        var reference = new Reference(referenceBus) { PC = 0x0200, S = 0x01, D = true };

        cpu.Step();
        reference.Step();
        Assert.AreEqual(State.Jammed, cpu.State);

        cpu.Reset();
        reference.Reset();
        Assert.AreEqual(7, cpu.Step());
        CollectionAssert.AreEqual(referenceBus.Log, bus.Log);
        Assert.AreEqual(Describe(reference), Describe(cpu));
        Assert.AreEqual(State.Fetch, cpu.State);
    }

    // RDY low repeats reads and lets writes through. Apart from the repeats nothing changes.
    [TestMethod]
    public void ReadyRepeatsReadCyclesOnly()
    {
        var random = new Random(6502);
        for (int opcode = 0; opcode < 256; opcode++)
        {
            var bus = new TestBus();
            var heldBus = new TestBus();
            random.NextBytes(bus.Memory);
            bus.Memory[0x0200] = (byte)opcode;
            bus.Memory.CopyTo(heldBus.Memory, 0);
            var cpu = new Cpu(bus) { PC = 0x0200, X = 0x80, Y = 0x90, S = 0xF0 };
            var held = new Cpu(heldBus) { PC = 0x0200, X = 0x80, Y = 0x90, S = 0xF0 };

            for (int n = 0; n < 50; n++)
            {
                BusCycle next = held.NextBusCycle;
                if (!next.IsWrite)
                {
                    State state = held.State;
                    held.Ready = false;
                    held.Tick();
                    Assert.AreEqual(state, held.State);
                    Assert.AreEqual(next, held.NextBusCycle);
                    heldBus.Log.RemoveAt(heldBus.Log.Count - 1);
                    held.Ready = true;
                }
                else
                {
                    held.Ready = false; // no effect on a write
                }
                held.Tick();
                held.Ready = true;
                cpu.Tick();
            }

            CollectionAssert.AreEqual(bus.Log, heldBus.Log, $"opcode {opcode:X2}");
            Assert.AreEqual(Describe(cpu), Describe(held), $"opcode {opcode:X2}");
        }
    }

    // Klaus Dormann's functional test ends in a "jmp *" at $3469 if everything passed; any other
    // such trap marks the check that failed (see the listing in Cpu/64doc). The reference must
    // get there in exactly as many cycles.
    [TestMethod]
    [Timeout(120_000, CooperativeCancellation = true)]
    public void KlausDormannFunctionalTestPasses()
    {
        byte[] program = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "6502_functional_test.bin"));
        var ram = new Ram();
        program.CopyTo(ram.Memory, 0);
        var cpu = new Cpu(ram) { PC = 0x0400 };

        ushort pc;
        do
        {
            pc = cpu.PC;
            cpu.Step();
        }
        while (cpu.PC != pc && cpu.Cycles < 200_000_000);
        Assert.AreEqual("3469", cpu.PC.ToString("X4"));

        var referenceRam = new Nmos6502.Ram();
        program.CopyTo(referenceRam.Memory, 0);
        var reference = new Reference(referenceRam) { PC = 0x0400 };
        do
        {
            pc = reference.PC;
            reference.Step();
        }
        while (reference.PC != pc);
        Assert.AreEqual(reference.Cycles, cpu.Cycles);
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];
        public byte Read(ushort address) => Memory[address];
        public void Write(ushort address, byte value) => Memory[address] = value;
    }

    private static string Describe(Cpu c) => Describe(c.PC, c.A, c.X, c.Y, c.S, c.P, c.State == State.Jammed);

    private static string Describe(Reference c) => Describe(c.PC, c.A, c.X, c.Y, c.S, c.P, c.Jammed);

    private static string Describe(ushort pc, byte a, byte x, byte y, byte s, byte p, bool jammed) =>
        $"PC={pc:X4} A={a:X2} X={x:X2} Y={y:X2} S={s:X2} P={p:X2} jammed={jammed}";
}
