namespace Nmos6502.Tests;

/// <summary>Decimal mode and the undocumented instructions, as 64doc describes them.</summary>
[TestClass]
public sealed class ArithmeticTests
{
    private static Cpu Run(byte a, bool carry, bool decimalMode, params byte[] program)
    {
        var m = new Machine(0x0200, program);
        m.Cpu.A = a;
        m.Cpu.C = carry;
        m.Cpu.D = decimalMode;
        m.Cpu.Step();
        return m.Cpu;
    }

    [TestMethod]
    [DataRow(0x09, 0x01, false, 0x10, false)]
    [DataRow(0x58, 0x46, true, 0x05, true)]
    [DataRow(0x99, 0x01, false, 0x00, true)]
    [DataRow(0x12, 0x34, false, 0x46, false)]
    public void DecimalAdc(int a, int operand, bool carryIn, int result, bool carryOut)
    {
        var cpu = Run((byte)a, carryIn, true, 0x69, (byte)operand);
        Assert.AreEqual((byte)result, cpu.A);
        Assert.AreEqual(carryOut, cpu.C);
    }

    [TestMethod]
    public void DecimalAdcZeroFlagComesFromBinarySum()
    {
        // 99 + 01 = 00 in BCD, but the binary sum is $9A, so the NMOS chip leaves Z clear.
        var cpu = Run(0x99, false, true, 0x69, 0x01);
        Assert.AreEqual(0x00, cpu.A);
        Assert.IsFalse(cpu.Z);
        // N comes from the half-adjusted sum ($A0), not from the result.
        Assert.IsTrue(cpu.N);
    }

    [TestMethod]
    public void DecimalAdcOverflowLikeHardware()
    {
        // $79 + $00 + C=1 = $80 in BCD; the half-adjusted sum is $80, so V and N are set.
        var cpu = Run(0x79, true, true, 0x69, 0x00);
        Assert.AreEqual(0x80, cpu.A);
        Assert.IsTrue(cpu.V);
        Assert.IsTrue(cpu.N);
    }

    [TestMethod]
    [DataRow(0x00, 0x01, true, 0x99, false)]
    [DataRow(0x46, 0x12, true, 0x34, true)]
    [DataRow(0x40, 0x13, true, 0x27, true)]
    [DataRow(0x32, 0x02, false, 0x29, true)]
    public void DecimalSbc(int a, int operand, bool carryIn, int result, bool carryOut)
    {
        var cpu = Run((byte)a, carryIn, true, 0xE9, (byte)operand);
        Assert.AreEqual((byte)result, cpu.A);
        Assert.AreEqual(carryOut, cpu.C);
    }

    [TestMethod]
    public void DecimalSbcFlagsAreBinary()
    {
        var cpu = Run(0x00, true, true, 0xE9, 0x01); // binary result $FF
        Assert.IsTrue(cpu.N);
        Assert.IsFalse(cpu.Z);
    }

    [TestMethod]
    public void BinaryAdcOverflow()
    {
        var cpu = Run(0x50, false, false, 0x69, 0x50);
        Assert.AreEqual(0xA0, cpu.A);
        Assert.IsTrue(cpu.V);
        Assert.IsFalse(cpu.C);
    }

    [TestMethod]
    public void ArrBinary()
    {
        // ($FF & $C0) = $C0, ROR with C=1 gives $E0; C = bit 6 = 1, V = bit6 ^ bit5 = 0.
        var cpu = Run(0xFF, true, false, 0x6B, 0xC0);
        Assert.AreEqual(0xE0, cpu.A);
        Assert.IsTrue(cpu.C);
        Assert.IsFalse(cpu.V);
        Assert.IsTrue(cpu.N);

        cpu = Run(0xFF, false, false, 0x6B, 0x40); // $40 -> $20: C=0, V=1
        Assert.AreEqual(0x20, cpu.A);
        Assert.IsFalse(cpu.C);
        Assert.IsTrue(cpu.V);
    }

    [TestMethod]
    public void ArrDecimalFixesUpNybbles()
    {
        // AND gives $66; ROR gives $33. AL=6: 6+0 > 5, so the low nybble gets +6 -> $39.
        // AH=6: 6+0 > 5, so C is set and the high nybble gets +6 -> $99.
        var cpu = Run(0xFF, false, true, 0x6B, 0x66);
        Assert.AreEqual(0x99, cpu.A);
        Assert.IsTrue(cpu.C);
        Assert.IsFalse(cpu.N); // N is the old carry
    }

    [TestMethod]
    public void SbxSubtractsFromAAndXWithoutBorrow()
    {
        var m = new Machine(0x0200, 0xCB, 0x01); // SBX #$01
        m.Cpu.A = 0xF0;
        m.Cpu.X = 0x3C; // A & X = $30
        m.Cpu.C = false; // borrow is ignored
        m.Cpu.D = true;  // and so is D
        m.Cpu.Step();
        Assert.AreEqual(0x2F, m.Cpu.X);
        Assert.IsTrue(m.Cpu.C);
        Assert.AreEqual(0xF0, m.Cpu.A);
    }

    [TestMethod]
    public void AncCopiesNegativeIntoCarry()
    {
        var cpu = Run(0x80, false, false, 0x0B, 0xFF);
        Assert.IsTrue(cpu.C);
        Assert.IsTrue(cpu.N);
    }

    [TestMethod]
    public void AneUsesMagicConstant()
    {
        var m = new Machine(0x0200, 0x8B, 0xFF); // ANE #$FF
        m.Cpu.A = 0x00;
        m.Cpu.X = 0xFF;
        m.Cpu.AneMagic = 0xEE;
        m.Cpu.Step();
        Assert.AreEqual(0xEE, m.Cpu.A);
    }

    [TestMethod]
    public void LxaLoadsBothRegisters()
    {
        var m = new Machine(0x0200, 0xAB, 0x0F);
        m.Cpu.A = 0x11;
        m.Cpu.LxaMagic = 0xFF;
        m.Cpu.Step();
        Assert.AreEqual(0x0F, m.Cpu.A);
        Assert.AreEqual(0x0F, m.Cpu.X);
    }

    [TestMethod]
    public void SloShiftsMemoryAndOrsIntoA()
    {
        var m = new Machine(0x0200, 0x07, 0x10); // SLO $10
        m[0x10] = 0x81;
        m.Cpu.A = 0x01;
        m.Cpu.Step();
        Assert.AreEqual(0x02, m[0x10]);
        Assert.AreEqual(0x03, m.Cpu.A);
        Assert.IsTrue(m.Cpu.C);
    }

    [TestMethod]
    public void RraRotatesThenAddsWithTheNewCarry()
    {
        var m = new Machine(0x0200, 0x67, 0x10); // RRA $10
        m[0x10] = 0x03; // ROR -> $01, C=1
        m.Cpu.A = 0x10;
        m.Cpu.Step();
        Assert.AreEqual(0x01, m[0x10]);
        Assert.AreEqual(0x12, m.Cpu.A); // $10 + $01 + 1
    }

    [TestMethod]
    public void DcpAndIsb()
    {
        var m = new Machine(0x0200, 0xC7, 0x10, 0xE7, 0x11); // DCP $10 ; ISB $11
        m[0x10] = 0x43;
        m[0x11] = 0x0F;
        m.Cpu.A = 0x42;
        m.Cpu.Step();
        Assert.AreEqual(0x42, m[0x10]);
        Assert.IsTrue(m.Cpu.Z);
        Assert.IsTrue(m.Cpu.C);
        m.Cpu.Step();
        Assert.AreEqual(0x10, m[0x11]);
        Assert.AreEqual(0x32, m.Cpu.A);
    }

    [TestMethod]
    public void LaxAndSax()
    {
        var m = new Machine(0x0200, 0xA7, 0x10, 0x87, 0x11); // LAX $10 ; SAX $11
        m[0x10] = 0x8F;
        m.Cpu.Step();
        Assert.AreEqual(0x8F, m.Cpu.A);
        Assert.AreEqual(0x8F, m.Cpu.X);
        m.Cpu.X = 0xF1;
        m.Cpu.Step();
        Assert.AreEqual(0x81, m[0x11]);
    }

    [TestMethod]
    public void LasAndsMemoryWithStackPointer()
    {
        var m = new Machine(0x0200, 0xBB, 0x00, 0x30); // LAS $3000,Y
        m[0x3000] = 0xF3;
        m.Cpu.S = 0x3F;
        m.Cpu.Step();
        Assert.AreEqual(0x33, m.Cpu.A);
        Assert.AreEqual(0x33, m.Cpu.X);
        Assert.AreEqual(0x33, m.Cpu.S);
    }

    [TestMethod]
    public void ShxStoresXAndHighBytePlusOne()
    {
        var m = new Machine(0x0200, 0x9E, 0x10, 0x30); // SHX $3010,Y
        m.Cpu.X = 0xFF;
        m.Cpu.Y = 0x01;
        m.Cpu.Step();
        Assert.AreEqual(0x31, m[0x3011]);
    }

    [TestMethod]
    public void ShyPageCrossStoresIntoAddressWithValueAsHighByte()
    {
        var m = new Machine(0x0200, 0x9C, 0xFF, 0x12); // SHY $12FF,X
        m.Cpu.Y = 0x05;
        m.Cpu.X = 0x01;
        m.Cpu.Step();
        // value = $05 & ($12 + 1) = $01; the target $1300 gets $01 as its high byte -> $0100.
        Assert.AreEqual(0x01, m[0x0100]);
        Assert.AreEqual(0x00, m[0x1300]);
    }

    [TestMethod]
    public void ShsSetsStackPointerToAAndX()
    {
        var m = new Machine(0x0200, 0x9B, 0x00, 0x30); // SHS $3000,Y
        m.Cpu.A = 0xF7;
        m.Cpu.X = 0x7F;
        m.Cpu.Step();
        Assert.AreEqual(0x77, m.Cpu.S);
        Assert.AreEqual(0x31, m[0x3000]);
    }

    [TestMethod]
    public void UndocumentedNopsReadTheirOperand()
    {
        var m = new Machine(0x0200, 0x1C, 0xFF, 0x30); // NOP $30FF,X crosses a page
        m.Cpu.X = 1;
        m.Step();
        Assert.HasCount(5, m.Bus.Log);
        Assert.AreEqual(0x3100, m.Bus.Log[^1].Address);
    }
}
