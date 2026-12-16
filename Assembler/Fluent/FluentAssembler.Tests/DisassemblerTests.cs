using FluentAssembler;

namespace FluentAssembler.Tests;

[TestClass]
public class DisassemblerTests
{
    [TestMethod]
    public void FormatsOperands()
    {
        byte[] code = [0x6C, 0xFF, 0x10, 0xB1, 0x40, 0xD0, 0xFE];
        Func<ushort, byte> peek = a => a - 0x1000 < code.Length ? code[a - 0x1000] : (byte)0;
        Assert.AreEqual("JMP ($10FF)", Disassembler.Disassemble(peek, 0x1000, out int len));
        Assert.AreEqual(3, len);
        Assert.AreEqual("LDA ($40),Y", Disassembler.Disassemble(peek, 0x1003, out len));
        Assert.AreEqual(2, len);
        Assert.AreEqual("BNE $1005", Disassembler.Disassemble(peek, 0x1005, out _));
    }

    [TestMethod]
    public void DisassemblesAssemblerOutput()
    {
        byte[] image = new Assembler(0x0600)
            .LdaImm(0x01)
            .Sta(0x0200)
            .LdxImm(0x05)
            .Label("LOOP")
            .Dex()
            .Bne("LOOP")
            .Asl()
            .LdaIndX(0x20)
            .LdxY(0x30)
            .Rts()
            .Build();

        CollectionAssert.AreEqual(
            new[]
            {
                "0600  A9 01     LDA #$01",
                "0602  8D 00 02  STA $0200",
                "0605  A2 05     LDX #$05",
                "0607  CA        DEX",
                "0608  D0 FD     BNE $0607",
                "060A  0A        ASL A",
                "060B  A1 20     LDA ($20,X)",
                "060D  B6 30     LDX $30,Y",
                "060F  60        RTS",
            },
            Disassembler.Disassemble(image, 0x0600).ToArray());
    }

    [TestMethod]
    public void UndocumentedOpcodesUse64DocNames()
    {
        byte[] code = [0x07, 0x10, 0x02];
        Func<ushort, byte> peek = a => a < code.Length ? code[a] : (byte)0;
        Assert.AreEqual("SLO $10", Disassembler.Disassemble(peek, 0, out _));
        Assert.AreEqual("JAM", Disassembler.Disassemble(peek, 2, out int len));
        Assert.AreEqual(1, len);
    }
}
