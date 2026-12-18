using static Claude6502.Tests.Access;

namespace Claude6502.Tests;

[TestClass]
public sealed class Wdc65C02Tests
{
    private static (TestBus Bus, Wdc65C02 Cpu) Create(params byte[] program)
    {
        var bus = new TestBus();
        bus.Load(0x0200, program);
        return (bus, new Wdc65C02(bus) { PC = 0x0200, S = 0xFD });
    }

    // No page crossed, D clear. B = branch, tested separately.
    private static readonly string[] CycleCounts =
    [
        "7 6 2 1 5 3 5 5 3 2 2 1 6 4 6 B",
        "B 5 5 1 5 4 6 5 2 4 2 1 6 4 6 B",
        "6 6 2 1 3 3 5 5 4 2 2 1 4 4 6 B",
        "B 5 5 1 4 4 6 5 2 4 2 1 4 4 6 B",
        "6 6 2 1 3 3 5 5 3 2 2 1 3 4 6 B",
        "B 5 5 1 4 4 6 5 2 4 3 1 8 4 6 B",
        "6 6 2 1 3 3 5 5 4 2 2 1 6 4 6 B",
        "B 5 5 1 4 4 6 5 2 4 4 1 6 4 6 B",
        "B 6 2 1 3 3 3 5 2 2 2 1 4 4 4 B",
        "B 6 5 1 4 4 4 5 2 5 2 1 4 5 5 B",
        "2 6 2 1 3 3 3 5 2 2 2 1 4 4 4 B",
        "B 5 5 1 4 4 4 5 2 4 2 1 4 4 4 B",
        "2 6 2 1 3 3 5 5 2 2 2 3 4 4 6 B",
        "B 5 5 1 4 4 6 5 2 4 3 3 4 4 7 B",
        "2 6 2 1 3 3 5 5 2 2 2 1 4 4 6 B",
        "B 5 5 1 4 4 6 5 2 4 4 1 4 4 7 B",
    ];

    [TestMethod]
    public void EveryOpcodeTakesItsDocumentedCycles()
    {
        var failures = new List<string>();
        for (int opcode = 0; opcode < 256; opcode++)
        {
            string expected = CycleCounts[opcode >> 4].Split(' ')[opcode & 15];
            if (expected == "B") continue;
            var (_, cpu) = Create((byte)opcode);
            int actual = cpu.Step();
            if (actual != int.Parse(expected)) failures.Add($"{opcode:X2}: expected {expected}, got {actual}");
        }
        Assert.IsEmpty(failures, string.Join('\n', failures));
    }

    /// <summary>In binary mode the documented opcodes compute the same on NMOS and CMOS chips.</summary>
    [TestMethod]
    public void DocumentedOpcodesComputeWhatTheNmosChipDoes()
    {
        var random = new Random(65);
        var bus = new TestBus();
        var nmosBus = new TestBus();
        random.NextBytes(bus.Memory);
        bus.Memory.CopyTo(nmosBus.Memory, 0);

        foreach (var opcode in Nmos6502.Opcodes.Table.Where(o => o.Documented && o.Code is not 0x6C))
        {
            for (int i = 0; i < 500; i++)
            {
                ushort pc = (ushort)random.Next(0x10000);
                bus[pc] = nmosBus[pc] = opcode.Code;
                byte a = (byte)random.Next(256), x = (byte)random.Next(256), y = (byte)random.Next(256);
                byte s = (byte)random.Next(256), p = (byte)(random.Next(256) & ~0x08);
                var cpu = new Wdc65C02(bus) { PC = pc, A = a, X = x, Y = y, S = s, P = p };
                var nmos = new Mos6502(nmosBus) { PC = pc, A = a, X = x, Y = y, S = s, P = p };
                bus.Log.Clear();
                nmosBus.Log.Clear();
                cpu.Step();
                nmos.Step();
                string context = $"{opcode.Mnemonic} ({opcode.Code:X2}), case {i}";
                Assert.AreEqual((nmos.PC, nmos.A, nmos.X, nmos.Y, nmos.S, nmos.P),
                                (cpu.PC, cpu.A, cpu.X, cpu.Y, cpu.S, cpu.P), context);
            }
        }
        CollectionAssert.AreEqual(nmosBus.Memory, bus.Memory);
    }

    [TestMethod]
    public void DecimalArithmeticIsCorrectAndSetsValidFlags()
    {
        static byte Bcd(int n) => (byte)(n / 10 << 4 | n % 10);

        for (int a = 0; a < 100; a++)
        for (int b = 0; b < 100; b++)
        for (int carry = 0; carry < 2; carry++)
        foreach (bool add in (bool[])[true, false])
        {
            var (_, cpu) = Create((byte)(add ? 0x69 : 0xE9), Bcd(b));
            cpu.A = Bcd(a);
            cpu.D = true;
            cpu.C = carry == 1;
            Assert.AreEqual(3, cpu.Step());

            int result = add ? a + b + carry : a - b - (1 - carry);
            byte expected = Bcd((result + 100) % 100);
            string context = $"{a} {(add ? '+' : '-')} {b}, carry {carry}";
            Assert.AreEqual(expected, cpu.A, context);
            Assert.AreEqual(add ? result >= 100 : result >= 0, cpu.C, context);
            Assert.AreEqual(expected == 0, cpu.Z, context);
            Assert.AreEqual(expected >= 0x80, cpu.N, context);
        }
    }

    [TestMethod]
    public void DecimalCycleReadsTheOperandAgain()
    {
        var (bus, cpu) = Create(0x6D, 0x00, 0x30); // ADC $3000
        bus[0x3000] = 0x05;
        cpu.D = true;
        cpu.A = 0x05;
        bus.AssertStep(cpu, R(0x0200, 0x6D), R(0x0201, 0x00), R(0x0202, 0x30), R(0x3000, 0x05), R(0x3000, 0x05));
        Assert.AreEqual(0x10, cpu.A);
    }

    [TestMethod]
    public void ReadModifyWriteReadsTwiceAndWritesOnce()
    {
        var (bus, cpu) = Create(0xE6, 0x10); // INC $10
        bus[0x10] = 0x41;
        bus.AssertStep(cpu, R(0x0200, 0xE6), R(0x0201, 0x10), R(0x10, 0x41), R(0x10, 0x41), W(0x10, 0x42));
    }

    [TestMethod]
    public void IndexingAcrossAPageNeverReadsAWrongAddress()
    {
        var (bus, cpu) = Create(0xBD, 0xFF, 0x30, 0x1E, 0xFF, 0x30); // LDA $30FF,X ; ASL $30FF,X
        bus[0x3100] = 0x21;
        cpu.X = 1;
        bus.AssertStep(cpu, R(0x0200, 0xBD), R(0x0201, 0xFF), R(0x0202, 0x30), R(0x0202, 0x30), R(0x3100, 0x21));
        bus.AssertStep(cpu, R(0x0203, 0x1E), R(0x0204, 0xFF), R(0x0205, 0x30), R(0x0205, 0x30),
                       R(0x3100, 0x21), R(0x3100, 0x21), W(0x3100, 0x42));
    }

    [TestMethod]
    public void JmpIndirectCarriesIntoThePointersHighByte()
    {
        var (bus, cpu) = Create(0x6C, 0xFF, 0x10); // JMP ($10FF)
        bus[0x10FF] = 0x34;
        bus[0x1100] = 0x12;
        bus.AssertStep(cpu, R(0x0200, 0x6C), R(0x0201, 0xFF), R(0x0202, 0x10), R(0x10FF, 0x34), R(0x1000, 0), R(0x1100, 0x12));
        Assert.AreEqual(0x1234, cpu.PC);
    }

    [TestMethod]
    public void JmpIndexedIndirectAddsX()
    {
        var (bus, cpu) = Create(0x7C, 0xF0, 0x10); // JMP ($10F0,X)
        cpu.X = 0x20;
        bus.Load(0x1110, 0x34, 0x12);
        bus.AssertStep(cpu, R(0x0200, 0x7C), R(0x0201, 0xF0), R(0x0202, 0x10), R(0x0201, 0xF0), R(0x1110, 0x34), R(0x1111, 0x12));
        Assert.AreEqual(0x1234, cpu.PC);
    }

    [TestMethod]
    public void ZeroPageIndirectLoadsAndStores()
    {
        var (bus, cpu) = Create(0xB2, 0xFF, 0x92, 0x10); // LDA ($FF) ; STA ($10)
        bus[0xFF] = 0x34;
        bus[0x00] = 0x12; // the pointer wraps in page zero
        bus[0x1234] = 0x99;
        bus.Load(0x10, 0x00, 0x40);
        Assert.AreEqual(5, cpu.Step());
        Assert.AreEqual(0x99, cpu.A);
        Assert.AreEqual(5, cpu.Step());
        Assert.AreEqual(0x99, bus[0x4000]);
    }

    [TestMethod]
    public void NewStackStoreAndAccumulatorInstructions()
    {
        // PHX ; PHY ; PLX ; PLY ; STZ $10 ; INC A ; DEC A ; DEC A
        var (bus, cpu) = Create(0xDA, 0x5A, 0xFA, 0x7A, 0x64, 0x10, 0x1A, 0x3A, 0x3A);
        cpu.X = 0x11;
        cpu.Y = 0x82;
        bus[0x10] = 0xFF;
        for (int i = 0; i < 5; i++) cpu.Step();
        Assert.AreEqual((0x82, 0x11, 0xFD), (cpu.X, cpu.Y, cpu.S));
        Assert.AreEqual(0, bus[0x10]);
        cpu.Step();
        Assert.AreEqual(1, cpu.A);
        cpu.Step();
        Assert.IsTrue(cpu.Z);
        cpu.Step();
        Assert.AreEqual(0xFF, cpu.A);
        Assert.IsTrue(cpu.N);
    }

    [TestMethod]
    public void TsbAndTrbTestThenChangeBits()
    {
        var (bus, cpu) = Create(0x04, 0x10, 0x14, 0x10); // TSB $10 ; TRB $10
        cpu.A = 0x0F;
        bus[0x10] = 0xF0;
        cpu.Step();
        Assert.AreEqual(0xFF, bus[0x10]);
        Assert.IsTrue(cpu.Z);
        cpu.Step();
        Assert.AreEqual(0xF0, bus[0x10]);
        Assert.IsFalse(cpu.Z);
    }

    [TestMethod]
    public void BitImmediateOnlyChangesZ()
    {
        var (_, cpu) = Create(0x89, 0xC0);
        cpu.A = 0x01;
        cpu.Step();
        Assert.IsTrue(cpu.Z);
        Assert.IsFalse(cpu.N);
        Assert.IsFalse(cpu.V);
    }

    [TestMethod]
    public void BitInstructionsUseTheBitInTheOpcode()
    {
        for (int bit = 0; bit < 8; bit++)
        {
            byte mask = (byte)(1 << bit);
            var (bus, cpu) = Create((byte)(0x87 | bit << 4), 0x10, (byte)(0x07 | bit << 4), 0x11); // SMB ; RMB
            bus[0x11] = 0xFF;
            cpu.Step();
            cpu.Step();
            Assert.AreEqual(mask, bus[0x10]);
            Assert.AreEqual((byte)~mask, bus[0x11]);

            foreach (bool set in (bool[])[false, true])
            foreach (bool branchIfSet in (bool[])[false, true])
            {
                (bus, cpu) = Create((byte)((branchIfSet ? 0x8F : 0x0F) | bit << 4), 0x10, 0x20);
                bus[0x10] = set ? mask : (byte)~mask;
                bool taken = set == branchIfSet;
                Assert.AreEqual(taken ? 6 : 5, cpu.Step());
                Assert.AreEqual(taken ? 0x0223 : 0x0203, cpu.PC);
            }
        }
    }

    [TestMethod]
    public void BranchesTakeACycleMoreAcrossPages()
    {
        var (_, cpu) = Create(0x80, 0x10); // BRA
        Assert.AreEqual(3, cpu.Step());
        Assert.AreEqual(0x0212, cpu.PC);

        (_, cpu) = Create(0x80, 0x80);
        Assert.AreEqual(4, cpu.Step());
        Assert.AreEqual(0x0182, cpu.PC);

        (_, cpu) = Create(0x0F, 0x10, 0x80); // BBR0
        Assert.AreEqual(7, cpu.Step());
        Assert.AreEqual(0x0183, cpu.PC);
    }

    [TestMethod]
    public void DummyReadsOfZeroPageIndexingAndBranches()
    {
        var (bus, cpu) = Create(0xB5, 0x10, 0x80, 0x7F, 0xEA); // LDA $10,X ; BRA
        cpu.X = 1;
        bus.AssertStep(cpu, R(0x0200, 0xB5), R(0x0201, 0x10), R(0x0010, 0), R(0x0011, 0));
        bus.AssertStep(cpu, R(0x0202, 0x80), R(0x0203, 0x7F), R(0x0204, 0xEA)); // to $0283

        (bus, cpu) = Create(0x80, 0x80); // BRA to $0182
        bus.AssertStep(cpu, R(0x0200, 0x80), R(0x0201, 0x80), R(0x0202, 0), R(0x0282, 0));

        (bus, cpu) = Create(0x0F, 0x10, 0x80); // BBR0 to $0183
        bus.AssertStep(cpu, R(0x0200, 0x0F), R(0x0201, 0x10), R(0x0010, 0), R(0x0010, 0), R(0x0202, 0x80),
                       R(0x0203, 0), R(0x0203, 0));
    }

    [TestMethod]
    public void WaiWithInterruptsDisabledContinuesAfterIrq()
    {
        var (_, cpu) = Create(0xCB, 0xE8); // WAI ; INX
        cpu.I = true;
        Assert.AreEqual(3, cpu.Step());
        Assert.IsTrue(cpu.Waiting);
        for (int i = 0; i < 10; i++) cpu.Tick();
        Assert.IsTrue(cpu.Waiting);

        cpu.IrqLine = true;
        cpu.Step();
        Assert.IsFalse(cpu.Waiting);
        cpu.Step();
        Assert.AreEqual(1, cpu.X);
    }

    [TestMethod]
    public void WaiWithInterruptsEnabledRunsTheHandlerAtOnce()
    {
        var (bus, cpu) = Create(0xCB, 0xE8);
        bus.Load(0xFFFE, 0x00, 0xA0);
        cpu.Step();
        cpu.IrqLine = true;
        cpu.Step();
        Assert.AreEqual(7, cpu.Step());
        Assert.AreEqual(0xA000, cpu.PC);
        Assert.AreEqual(0, cpu.X);
        Assert.AreEqual((0x02, 0x01), (bus[0x01FD], bus[0x01FC])); // returns to the INX
    }

    [TestMethod]
    public void StpStopsUntilReset()
    {
        var (bus, cpu) = Create(0xDB, 0xE8);
        bus.Load(0xFFFC, 0x01, 0x02);
        cpu.Step();
        cpu.NmiLine = cpu.IrqLine = true;
        for (int i = 0; i < 10; i++) cpu.Step();
        Assert.IsTrue(cpu.Halted);
        cpu.Reset();
        Assert.AreEqual(7, cpu.Step());
        Assert.IsFalse(cpu.Halted);
        cpu.Step();
        Assert.AreEqual(1, cpu.X);
    }

    [TestMethod]
    public void NmiDuringBrkIsTakenAfterIt()
    {
        var (bus, cpu) = Create(0x00, 0x00);
        bus.Load(0xFFFA, 0x00, 0x90);
        bus.Load(0xFFFE, 0x00, 0xA0);
        bus[0xA000] = 0xEA;
        cpu.D = true;
        cpu.Tick();
        cpu.Tick();
        cpu.NmiLine = true;
        cpu.Step();
        Assert.AreEqual(0xA000, cpu.PC);
        Assert.IsFalse(cpu.D);
        Assert.AreEqual(0x38, bus[0x01FB], "the pushed P still has D, and B is set");
        cpu.Step(); // the handler's first instruction
        cpu.Step();
        Assert.AreEqual(0x9000, cpu.PC);
    }

    [TestMethod]
    public void OneCycleNopsHoldOffInterrupts()
    {
        var (bus, cpu) = Create(0x03, 0x03, 0xEA, 0xEA);
        bus.Load(0xFFFE, 0x00, 0xA0);
        cpu.IrqLine = true;
        Assert.AreEqual(1, cpu.Step());
        Assert.AreEqual(1, cpu.Step());
        Assert.AreEqual(2, cpu.Step());
        Assert.AreEqual(7, cpu.Step());
        Assert.AreEqual(0xA000, cpu.PC);
    }
}
