using FluentAssembler;

namespace FluentAssembler.Tests;

[TestClass]
public class AssemblerTests
{
    [TestMethod]
    public void AssemblesSimpleProgramWithOrgAndLabels()
    {
        byte[] image = new Assembler(0x0600)
            .LdaImm(0x01)
            .Sta(0x0200)
            .LdxImm(0x05)
            .Label("LOOP")
            .Dex()
            .Bne("LOOP")
            .Build();

        CollectionAssert.AreEqual(
            new byte[] { 0xA9, 0x01, 0x8D, 0x00, 0x02, 0xA2, 0x05, 0xCA, 0xD0, 0xFD },
            image);
    }

    [TestMethod]
    public void ZeroPageOperandUsesShortEncoding()
    {
        byte[] image = new Assembler().Lda((ushort)0x10).Build();

        CollectionAssert.AreEqual(new byte[] { 0xA5, 0x10 }, image);
    }

    [TestMethod]
    public void AbsoluteOperandUsesLongEncoding()
    {
        byte[] image = new Assembler().Lda((ushort)0x1234).Build();

        CollectionAssert.AreEqual(new byte[] { 0xAD, 0x34, 0x12 }, image);
    }

    [TestMethod]
    public void ForwardReferenceDefaultsToAbsoluteEncoding()
    {
        byte[] image = new Assembler()
            .Jmp("FAR")
            .Label("FAR")
            .Nop()
            .Build();

        CollectionAssert.AreEqual(new byte[] { 0x4C, 0x03, 0x80, 0xEA }, image);
    }

    [TestMethod]
    public void BackwardReferenceToKnownLabelUsesZeroPageEncoding()
    {
        byte[] image = new Assembler()
            .Define("ZP", (byte)0x00)
            .Nop()
            .Lda("ZP")
            .Build();

        CollectionAssert.AreEqual(new byte[] { 0xEA, 0xA5, 0x00 }, image);
    }

    [TestMethod]
    public void DefineAssignsNamedConstant()
    {
        byte[] image = new Assembler()
            .Define("PORT", (byte)0x20)
            .Lda("PORT")
            .Build();

        CollectionAssert.AreEqual(new byte[] { 0xA5, 0x20 }, image);
    }

    [TestMethod]
    public void DefiningSameLabelTwiceThrows()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            new Assembler().Label("START").Nop().Label("START"));
    }

    [TestMethod]
    public void OrgMovesWriteCursor()
    {
        byte[] image = new Assembler(0x8000)
            .Nop()
            .Org(0x8010)
            .Brk()
            .Build();

        Assert.AreEqual(0x11, image.Length);
        Assert.AreEqual(0xEA, image[0]);
        Assert.AreEqual(0x00, image[1]);
        Assert.AreEqual(0x00, image[0xF]);
        Assert.AreEqual(0x00, image[0x10]);
    }

    [TestMethod]
    public void OrgBeforeOriginThrows()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            new Assembler(0x8000).Org(0x7FFF));
    }

    [TestMethod]
    public void ByteAndWordEmitRawData()
    {
        byte[] image = new Assembler().Byte(0x42).Word((ushort)0x1234).Build();

        CollectionAssert.AreEqual(new byte[] { 0x42, 0x34, 0x12 }, image);
    }

    [TestMethod]
    public void AsciizWritesStringAndTerminator()
    {
        byte[] image = new Assembler().Asciiz("AB").Build();

        CollectionAssert.AreEqual(new byte[] { 0x41, 0x42, 0x00 }, image);
    }

    [TestMethod]
    public void BuildPadsToRequestedSize()
    {
        byte[] image = new Assembler().Nop().Build(4);

        CollectionAssert.AreEqual(new byte[] { 0xEA, 0x00, 0x00, 0x00 }, image);
    }

    [TestMethod]
    public void IndexedZeroPageOrAbsoluteUsesShortEncodingWhenResolvable()
    {
        byte[] image = new Assembler().IncX((ushort)0x10).Build();

        CollectionAssert.AreEqual(new byte[] { 0xF6, 0x10 }, image);
    }

    [TestMethod]
    public void IndexedZeroPageOrAbsoluteUsesLongEncodingWhenResolvable()
    {
        byte[] image = new Assembler().IncX((ushort)0x1234).Build();

        CollectionAssert.AreEqual(new byte[] { 0xFE, 0x34, 0x12 }, image);
    }
}
