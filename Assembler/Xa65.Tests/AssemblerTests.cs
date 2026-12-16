using Xa65;

namespace Xa65.Tests;

[TestClass]
public class AssemblerTests
{
    [TestMethod]
    public void AssemblesSimpleProgramWithOrgAndLabels()
    {
        const string source = """
            .org $0600
            START:
                LDA #$01
                STA $0200
                LDX #$05
            LOOP:
                DEX
                BNE LOOP
                JMP START
            """;

        ObjectModule module = new Assembler().Assemble(source);

        Assert.AreEqual(0x0600, module.OriginAddress);
        CollectionAssert.AreEqual(
            new byte[] { 0xA9, 0x01, 0x8D, 0x00, 0x02, 0xA2, 0x05, 0xCA, 0xD0, 0xFD, 0x4C, 0x00, 0x06 },
            module.Bytes);
        Assert.AreEqual(0x0600, module.AllSymbols["START"]);
        Assert.AreEqual(0x0607, module.AllSymbols["LOOP"]);
    }

    [TestMethod]
    public void ZeroPageOperandUsesShortEncoding()
    {
        const string source = """
            .org $1000
            LDA $10
            """;

        ObjectModule module = new Assembler().Assemble(source);

        CollectionAssert.AreEqual(new byte[] { 0xA5, 0x10 }, module.Bytes);
    }

    [TestMethod]
    public void AbsoluteOperandUsesLongEncoding()
    {
        const string source = """
            .org $1000
            LDA $1234
            """;

        ObjectModule module = new Assembler().Assemble(source);

        CollectionAssert.AreEqual(new byte[] { 0xAD, 0x34, 0x12 }, module.Bytes);
    }

    [TestMethod]
    public void ForwardReferenceDefaultsToAbsoluteEncoding()
    {
        const string source = """
            .org $1000
                JMP FAR
            FAR:
                NOP
            """;

        ObjectModule module = new Assembler().Assemble(source);

        CollectionAssert.AreEqual(new byte[] { 0x4C, 0x03, 0x10, 0xEA }, module.Bytes);
    }

    [TestMethod]
    public void SupportsByteWordAndTextDirectives()
    {
        const string source = """
            .org $2000
            VALUE = $42
            .byte 1, 2, VALUE
            .word $1234
            .text "AB"
            """;

        ObjectModule module = new Assembler().Assemble(source);

        CollectionAssert.AreEqual(new byte[] { 1, 2, 0x42, 0x34, 0x12, (byte)'A', (byte)'B' }, module.Bytes);
    }

    [TestMethod]
    public void IndirectIndexedAndImmediateAddressingModesEncodeCorrectly()
    {
        const string source = """
            .org $3000
                LDA #$10
                STA ($20),Y
                LDA ($30,X)
                JMP ($4000)
            """;

        ObjectModule module = new Assembler().Assemble(source);

        CollectionAssert.AreEqual(
            new byte[] { 0xA9, 0x10, 0x91, 0x20, 0xA1, 0x30, 0x6C, 0x00, 0x40 },
            module.Bytes);
    }

    [TestMethod]
    public void UndefinedLocalSymbolThrowsAssemblerException()
    {
        const string source = """
            .org $1000
            .byte UNKNOWN
            """;

        Assert.ThrowsExactly<AssemblerException>(() => new Assembler().Assemble(source));
    }

    [TestMethod]
    public void ExportedSymbolIsAvailableOnModule()
    {
        const string source = """
            .org $1000
            .global ENTRY
            ENTRY:
                RTS
            """;

        ObjectModule module = new Assembler().Assemble(source);

        Assert.AreEqual(0x1000, module.ExportedSymbols["ENTRY"]);
    }

    [TestMethod]
    public void ExternSymbolProducesRelocation()
    {
        const string source = """
            .org $1000
            .extern HELPER
                JSR HELPER
            """;

        ObjectModule module = new Assembler().Assemble(source);

        Assert.AreEqual(1, module.Relocations.Count);
        Relocation relocation = module.Relocations[0];
        Assert.AreEqual("HELPER", relocation.SymbolName);
        Assert.AreEqual(2, relocation.Size);
        Assert.AreEqual(1, relocation.Offset);
    }
}
