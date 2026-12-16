using Xa65;

namespace Xa65.Tests;

[TestClass]
public class LinkerTests
{
    [TestMethod]
    public void LinksTwoModulesAndResolvesExternalReference()
    {
        const string mainSource = """
            .org $1000
            .extern HELPER
                JSR HELPER
                NOP
            """;

        const string helperSource = """
            .org $2000
            .global HELPER
            HELPER:
                RTS
            """;

        var assembler = new Assembler();
        ObjectModule main = assembler.Assemble(mainSource);
        ObjectModule helper = assembler.Assemble(helperSource);

        LinkedProgram program = Linker.Link([main, helper]);

        Assert.AreEqual(0x1000, program.BaseAddress);
        Assert.AreEqual(0x20, program.Bytes[0]);
        Assert.AreEqual(0x00, program.Bytes[1]);
        Assert.AreEqual(0x20, program.Bytes[2]);
        Assert.AreEqual(0xEA, program.Bytes[3]);
        Assert.AreEqual(0x60, program.Bytes[0x2000 - 0x1000]);
        Assert.AreEqual(0x2000, program.Symbols["HELPER"]);
    }

    [TestMethod]
    public void OverlappingModulesThrowLinkerException()
    {
        var assembler = new Assembler();
        ObjectModule a = assembler.Assemble(".org $1000\nNOP");
        ObjectModule b = assembler.Assemble(".org $1000\nNOP");

        Assert.ThrowsExactly<LinkerException>(() => Linker.Link([a, b]));
    }

    [TestMethod]
    public void UnresolvedExternThrowsLinkerException()
    {
        const string source = """
            .org $1000
            .extern MISSING
                JSR MISSING
            """;

        ObjectModule module = new Assembler().Assemble(source);

        Assert.ThrowsExactly<LinkerException>(() => Linker.Link([module]));
    }

    [TestMethod]
    public void FillsGapsBetweenModulesWithFillByte()
    {
        var assembler = new Assembler();
        ObjectModule a = assembler.Assemble(".org $1000\nNOP");
        ObjectModule b = assembler.Assemble(".org $1005\nNOP");

        LinkedProgram program = Linker.Link([a, b], fillByte: 0xFF);

        Assert.AreEqual(0xEA, program.Bytes[0]);
        Assert.AreEqual(0xFF, program.Bytes[1]);
        Assert.AreEqual(0xFF, program.Bytes[2]);
        Assert.AreEqual(0xFF, program.Bytes[3]);
        Assert.AreEqual(0xFF, program.Bytes[4]);
        Assert.AreEqual(0xEA, program.Bytes[5]);
    }
}
