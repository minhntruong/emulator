using static Nmos6502.Tests.Machine;

namespace Nmos6502.Tests;

/// <summary>The per-cycle bus tables of 64doc, checked access by access.</summary>
[TestClass]
public sealed class BusCycleTests
{
    private static void AssertBus(List<BusCycle> actual, params BusCycle[] expected) =>
        CollectionAssert.AreEqual(expected, actual,
            $"\nexpected: {string.Join(", ", expected)}\nactual:   {string.Join(", ", actual)}");

    [TestMethod]
    public void ImpliedReadsNextOpcodeAndDiscardsIt()
    {
        var m = new Machine(0x0200, 0xE8, 0xEA); // INX
        AssertBus(m.Step(), R(0x0200, 0xE8), R(0x0201, 0xEA));
        Assert.AreEqual(0x0201, m.Cpu.PC);
    }

    [TestMethod]
    public void ZeroPageReadModifyWriteWritesOldValueThenNew()
    {
        var m = new Machine(0x0200, 0xE6, 0x10); // INC $10
        m[0x10] = 0x41;
        AssertBus(m.Step(), R(0x0200, 0xE6), R(0x0201, 0x10), R(0x0010, 0x41), W(0x0010, 0x41), W(0x0010, 0x42));
    }

    [TestMethod]
    public void ZeroPageIndexedWrapsWithinPageZero()
    {
        var m = new Machine(0x0200, 0xB5, 0xFF); // LDA $FF,X
        m.Cpu.X = 0x02;
        m[0x0001] = 0x77;
        m[0x0101] = 0x99;
        AssertBus(m.Step(), R(0x0200, 0xB5), R(0x0201, 0xFF), R(0x00FF, 0), R(0x0001, 0x77));
        Assert.AreEqual(0x77, m.Cpu.A);
    }

    [TestMethod]
    public void AbsoluteIndexedReadAddsCycleOnlyWhenCrossingPage()
    {
        var m = new Machine(0x0200, 0xBD, 0x10, 0x30, 0xBD, 0xF0, 0x30); // LDA $3010,X ; LDA $30F0,X
        m.Cpu.X = 0x20;
        m[0x3030] = 1;
        m[0x3110] = 2;
        Assert.HasCount(4, m.Step());
        AssertBus(m.Step(), R(0x0203, 0xBD), R(0x0204, 0xF0), R(0x0205, 0x30), R(0x3010, 0), R(0x3110, 2));
    }

    [TestMethod]
    public void AbsoluteIndexedWriteAlwaysReadsUnfixedAddressFirst()
    {
        var m = new Machine(0x0200, 0x9D, 0x10, 0x30); // STA $3010,X
        m.Cpu.X = 0x01;
        m.Cpu.A = 0x5A;
        AssertBus(m.Step(), R(0x0200, 0x9D), R(0x0201, 0x10), R(0x0202, 0x30), R(0x3011, 0), W(0x3011, 0x5A));
    }

    [TestMethod]
    public void AbsoluteIndexedReadModifyWriteTakesSevenCycles()
    {
        var m = new Machine(0x0200, 0x1E, 0xFF, 0x30); // ASL $30FF,X
        m.Cpu.X = 0x01;
        m[0x3100] = 0x81;
        AssertBus(m.Step(), R(0x0200, 0x1E), R(0x0201, 0xFF), R(0x0202, 0x30), R(0x3000, 0),
                  R(0x3100, 0x81), W(0x3100, 0x81), W(0x3100, 0x02));
        Assert.IsTrue(m.Cpu.C);
    }

    [TestMethod]
    public void IndexedIndirectWrapsPointerInPageZero()
    {
        var m = new Machine(0x0200, 0xA1, 0xFE); // LDA ($FE,X)
        m.Cpu.X = 0x01;
        m[0x00FF] = 0x34;
        m[0x0000] = 0x12;
        m[0x1234] = 0xAB;
        AssertBus(m.Step(), R(0x0200, 0xA1), R(0x0201, 0xFE), R(0x00FE, 0), R(0x00FF, 0x34),
                  R(0x0000, 0x12), R(0x1234, 0xAB));
    }

    [TestMethod]
    public void IndirectIndexedWriteTakesSixCycles()
    {
        var m = new Machine(0x0200, 0x91, 0x40); // STA ($40),Y
        m[0x40] = 0xF0;
        m[0x41] = 0x20;
        m.Cpu.Y = 0x20;
        m.Cpu.A = 0x11;
        AssertBus(m.Step(), R(0x0200, 0x91), R(0x0201, 0x40), R(0x0040, 0xF0), R(0x0041, 0x20),
                  R(0x2010, 0), W(0x2110, 0x11));
    }

    [TestMethod]
    public void JmpIndirectDoesNotCarryIntoHighByte()
    {
        var m = new Machine(0x0200, 0x6C, 0xFF, 0x10); // JMP ($10FF)
        m[0x10FF] = 0x34;
        m[0x1000] = 0x12;
        m[0x1100] = 0x56;
        AssertBus(m.Step(), R(0x0200, 0x6C), R(0x0201, 0xFF), R(0x0202, 0x10), R(0x10FF, 0x34), R(0x1000, 0x12));
        Assert.AreEqual(0x1234, m.Cpu.PC);
    }

    [TestMethod]
    public void JsrPushesAddressOfItsLastByte()
    {
        var m = new Machine(0x0200, 0x20, 0x00, 0x30); // JSR $3000
        AssertBus(m.Step(), R(0x0200, 0x20), R(0x0201, 0x00), R(0x01FD, 0), W(0x01FD, 0x02),
                  W(0x01FC, 0x02), R(0x0202, 0x30));
        Assert.AreEqual(0x3000, m.Cpu.PC);
        Assert.AreEqual(0xFB, m.Cpu.S);
    }

    [TestMethod]
    public void RtsReturnsToTheByteAfterJsr()
    {
        var m = new Machine(0x0200, 0x20, 0x00, 0x30, 0xEA);
        m[0x3000] = 0x60; // RTS
        m.Step();
        var cycles = m.Step();
        Assert.HasCount(6, cycles);
        Assert.AreEqual(0x0203, m.Cpu.PC);
    }

    [TestMethod]
    public void BranchTakesTwoThreeOrFourCycles()
    {
        var m = new Machine(0x02F0, 0xD0, 0x02, 0xF0, 0x7F); // BNE +2 (taken), BEQ (not taken)
        m.Cpu.Z = false;
        Assert.HasCount(3, m.Step());
        Assert.AreEqual(0x02F4, m.Cpu.PC);

        m = new Machine(0x02F0, 0xF0, 0x7F);
        m.Cpu.Z = false;
        Assert.HasCount(2, m.Step());

        m = new Machine(0x02F0, 0xD0, 0x20); // crosses to $0312
        m.Cpu.Z = false;
        AssertBus(m.Step(), R(0x02F0, 0xD0), R(0x02F1, 0x20), R(0x02F2, 0), R(0x0212, 0));
        Assert.AreEqual(0x0312, m.Cpu.PC);
    }

    [TestMethod]
    public void BrkPushesPcPlusTwoAndBreakFlag()
    {
        var m = new Machine(0x0200, 0x00, 0xEA);
        m[0xFFFE] = 0x00;
        m[0xFFFF] = 0x40;
        m.Cpu.P = 0x00;
        var cycles = m.Step();
        AssertBus(cycles, R(0x0200, 0x00), R(0x0201, 0xEA), W(0x01FD, 0x02), W(0x01FC, 0x02),
                  W(0x01FB, 0x30), R(0xFFFE, 0x00), R(0xFFFF, 0x40));
        Assert.AreEqual(0x4000, m.Cpu.PC);
        Assert.IsTrue(m.Cpu.I);
    }

    [TestMethod]
    public void ResetReadsStackInsteadOfWriting()
    {
        var m = new Machine();
        m[0xFFFC] = 0x00;
        m[0xFFFD] = 0xE0;
        m.Cpu.S = 0x00;
        m.Cpu.Reset();
        Assert.IsTrue(m.Bus.Log.All(c => c.Access == BusAccess.Read));
        Assert.HasCount(7, m.Bus.Log);
        Assert.AreEqual(0xE000, m.Cpu.PC);
        Assert.AreEqual(0xFD, m.Cpu.S);
    }
}
