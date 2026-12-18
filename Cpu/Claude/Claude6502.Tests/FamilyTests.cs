using static Claude6502.Tests.Access;

namespace Claude6502.Tests;

/// <summary>Behaviour that comes from the base class, checked on all three processors.</summary>
[TestClass]
public sealed class FamilyTests
{
    private static CpuBase Create(string name, IBus bus) => name switch
    {
        nameof(Mos6502) => new Mos6502(bus),
        nameof(Ricoh2A03) => new Ricoh2A03(bus),
        _ => new Wdc65C02(bus),
    };

    /// <summary>Klaus Dormann's test covers decimal mode, so the 2A03 cannot run it.</summary>
    [TestMethod]
    [DataRow(nameof(Mos6502))]
    [DataRow(nameof(Wdc65C02))]
    public void PassesTheFunctionalTest(string name)
    {
        byte[] image = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "6502_functional_test.bin"));
        var ram = new PlainRam();
        image.CopyTo(ram.Memory, 0);
        CpuBase cpu = Create(name, ram);
        cpu.PC = 0x0400;

        ushort before;
        do
        {
            before = cpu.PC;
            cpu.Step();
        }
        while (cpu.PC != before && cpu.Cycles < 200_000_000);

        Assert.AreEqual(0x3469, cpu.PC, $"trapped at {cpu.PC:X4}"); // the "success" trap
    }

    private sealed class PlainRam : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];
        public byte Read(ushort address) => Memory[address];
        public void Write(ushort address, byte value) => Memory[address] = value;
    }

    [TestMethod]
    [DataRow(nameof(Mos6502))]
    [DataRow(nameof(Ricoh2A03))]
    [DataRow(nameof(Wdc65C02))]
    public void EachTickIsOneBusAccessThatThePinsAnnounce(string name)
    {
        var bus = new TestBus();
        bus.Load(0x0200, 0xE6, 0x10, 0x20, 0x00, 0x03); // INC $10 ; JSR $0300
        bus.Load(0x0300, 0x91, 0x10, 0x60);             // STA ($10),Y ; RTS
        bus.Load(0x0010, 0x7F, 0x04);
        CpuBase cpu = Create(name, bus);
        cpu.PC = 0x0200;
        cpu.S = 0xFD;

        while (cpu.PC != 0x0205 || !cpu.AtInstructionBoundary)
        {
            ushort address = cpu.AddressBus;
            bool write = cpu.IsWriteCycle;
            int before = bus.Log.Count;
            cpu.Tick();
            Assert.HasCount(before + 1, bus.Log);
            Assert.AreEqual(address, bus.Log[^1].Address);
            Assert.AreEqual(write, bus.Log[^1].Kind == 'W');
            Assert.IsLessThan(100L, cpu.Cycles, "did not return");
        }
        Assert.AreEqual(5 + 6 + 6 + 6, cpu.Cycles);
    }

    [TestMethod]
    [DataRow(nameof(Mos6502))]
    [DataRow(nameof(Ricoh2A03))]
    [DataRow(nameof(Wdc65C02))]
    public void ResetTakesSevenCyclesAndWritesNothing(string name)
    {
        var bus = new TestBus();
        bus.Load(0xFFFC, 0x00, 0xE0);
        CpuBase cpu = Create(name, bus);
        cpu.D = true;
        cpu.Tick(); // interrupt a BRK
        cpu.Reset();
        bus.AssertStep(cpu, R(0x0001, 0), R(0x0001, 0), R(0x0100, 0), R(0x01FF, 0), R(0x01FE, 0),
                       R(0xFFFC, 0x00), R(0xFFFD, 0xE0));
        Assert.AreEqual(0xE000, cpu.PC);
        Assert.AreEqual(0xFD, cpu.S);
        Assert.IsTrue(cpu.I);
        Assert.AreEqual(name != nameof(Wdc65C02), cpu.D);
    }

    [TestMethod]
    [DataRow(nameof(Mos6502), true)]
    [DataRow(nameof(Ricoh2A03), true)]
    [DataRow(nameof(Wdc65C02), false)]
    public void ReadyRepeatsReadsAndOnNmosLetsWritesThrough(string name, bool writesPass)
    {
        var bus = new TestBus();
        bus.Load(0x0200, 0xA5, 0x10, 0x85, 0x11); // LDA $10 ; STA $11
        bus[0x10] = 0x42;
        CpuBase cpu = Create(name, bus);
        cpu.PC = 0x0200;

        cpu.Tick();
        cpu.Tick();
        cpu.Ready = false;
        cpu.Tick();
        Assert.AreEqual(1, cpu.Step(), "Step must not hang while RDY is low");
        Assert.AreEqual(R(0x10, 0x42), bus.Log[^1]);
        Assert.IsFalse(cpu.AtInstructionBoundary);
        cpu.Ready = true;
        cpu.Step();
        Assert.AreEqual(0x42, cpu.A);

        cpu.Tick();
        cpu.Tick();
        Assert.IsTrue(cpu.IsWriteCycle);
        cpu.Ready = false;
        cpu.Tick();
        Assert.AreEqual(writesPass ? 0x42 : 0x00, bus[0x11]);
        cpu.Ready = true;
        if (!writesPass) cpu.Tick();
        Assert.AreEqual(0x42, bus[0x11]);
        Assert.IsTrue(cpu.AtInstructionBoundary);
    }

    [TestMethod]
    [DataRow(nameof(Mos6502))]
    [DataRow(nameof(Ricoh2A03))]
    [DataRow(nameof(Wdc65C02))]
    public void CliDelaysAWaitingIrqByOneInstruction(string name)
    {
        var bus = new TestBus();
        bus.Load(0x0200, 0x58, 0xEA, 0xEA); // CLI ; NOP
        bus.Load(0xFFFE, 0x00, 0xA0);
        CpuBase cpu = Create(name, bus);
        cpu.PC = 0x0200;
        cpu.S = 0xFD;
        cpu.I = true;
        cpu.IrqLine = true;

        cpu.Step();
        cpu.Step();
        Assert.AreEqual(0x0202, cpu.PC);
        Assert.AreEqual(7, cpu.Step());
        Assert.AreEqual(0xA000, cpu.PC);
        Assert.AreEqual(0x20, bus[0x01FB], "B must be clear");
    }

    [TestMethod]
    [DataRow(nameof(Mos6502))]
    [DataRow(nameof(Ricoh2A03))]
    [DataRow(nameof(Wdc65C02))]
    public void PcAdvancesInTheCycleThatReadsTheByte(string name)
    {
        // LDA $3000 ; LDA #0 ; BRK ; JMP $0203
        foreach (byte[] program in (byte[][])[[0xAD, 0x00, 0x30], [0xA9, 0x00], [0x00, 0x00], [0x4C, 0x03, 0x02]])
        {
            var bus = new TestBus();
            bus.Load(0x0200, program);
            CpuBase cpu = Create(name, bus);
            cpu.PC = 0x0200;
            for (int i = 1; i < program.Length; i++)
            {
                cpu.Tick();
                Assert.AreEqual(0x0200 + i, cpu.PC, $"opcode {program[0]:X2}");
                Assert.AreEqual(cpu.PC, cpu.AddressBus);
            }
        }
    }

    [TestMethod]
    public void DecimalModeOnlyWorksWhereItExists()
    {
        foreach (var (name, expected) in new[]
                 { (nameof(Mos6502), 0x10), (nameof(Ricoh2A03), 0x0A), (nameof(Wdc65C02), 0x10) })
        {
            var bus = new TestBus();
            bus.Load(0x0200, 0xF8, 0xA9, 0x09, 0x69, 0x01); // SED ; LDA #9 ; ADC #1
            CpuBase cpu = Create(name, bus);
            cpu.PC = 0x0200;
            for (int i = 0; i < 3; i++) cpu.Step();
            Assert.AreEqual(expected, cpu.A, name);
            Assert.IsTrue(cpu.D, name);
        }
    }
}
