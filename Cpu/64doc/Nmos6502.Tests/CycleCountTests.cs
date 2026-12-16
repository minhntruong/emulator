namespace Nmos6502.Tests;

[TestClass]
public sealed class CycleCountTests
{
    // Base cycle counts of all opcodes, with no page crossing. 0 = JAM, B = branch (tested elsewhere).
    private static readonly string[] Expected =
    [
        "7 6 0 8 3 3 5 5 3 2 2 2 4 4 6 6",
        "B 5 0 8 4 4 6 6 2 4 2 7 4 4 7 7",
        "6 6 0 8 3 3 5 5 4 2 2 2 4 4 6 6",
        "B 5 0 8 4 4 6 6 2 4 2 7 4 4 7 7",
        "6 6 0 8 3 3 5 5 3 2 2 2 3 4 6 6",
        "B 5 0 8 4 4 6 6 2 4 2 7 4 4 7 7",
        "6 6 0 8 3 3 5 5 4 2 2 2 5 4 6 6",
        "B 5 0 8 4 4 6 6 2 4 2 7 4 4 7 7",
        "2 6 2 6 3 3 3 3 2 2 2 2 4 4 4 4",
        "B 6 0 6 4 4 4 4 2 5 2 5 5 5 5 5",
        "2 6 2 6 3 3 3 3 2 2 2 2 4 4 4 4",
        "B 5 0 5 4 4 4 4 2 4 2 4 4 4 4 4",
        "2 6 2 8 3 3 5 5 2 2 2 2 4 4 6 6",
        "B 5 0 8 4 4 6 6 2 4 2 7 4 4 7 7",
        "2 6 2 8 3 3 5 5 2 2 2 2 4 4 6 6",
        "B 5 0 8 4 4 6 6 2 4 2 7 4 4 7 7",
    ];

    [TestMethod]
    public void EveryOpcodeTakesTheDocumentedNumberOfCycles()
    {
        var failures = new List<string>();
        for (int opcode = 0; opcode < 256; opcode++)
        {
            string expected = Expected[opcode >> 4].Split(' ')[opcode & 15];
            if (expected is "B" or "0") continue;

            var m = new Machine(0x0200, (byte)opcode, 0x00, 0x00);
            m.Step();
            int actual = m.Bus.Log.Count;
            if (actual != int.Parse(expected))
                failures.Add($"${opcode:X2} {Opcodes.Table[opcode].Mnemonic}: expected {expected}, got {actual}");
        }
        Assert.IsEmpty(failures, string.Join("\n", failures));
    }

    [TestMethod]
    public void JamHaltsUntilReset()
    {
        var m = new Machine(0x0200, 0x02, 0xEA);
        m[0xFFFC] = 0x00;
        m[0xFFFD] = 0x02;
        m.Cpu.Step();
        Assert.IsTrue(m.Cpu.Jammed);
        m.Cpu.Step();
        m.Cpu.Step();
        Assert.AreEqual(0x0201, m.Cpu.PC); // PC stays on the byte after the opcode
        m.Cpu.Reset();
        Assert.IsFalse(m.Cpu.Jammed);
        Assert.AreEqual(0x0200, m.Cpu.PC);
    }

    [TestMethod]
    public void TableHasThe151DocumentedOpcodes()
    {
        Assert.AreEqual(151, Opcodes.Table.Count(o => o.Documented));
        Assert.AreEqual(12, Opcodes.Table.Count(o => o.Mnemonic == Mnemonic.JAM));
    }

    [TestMethod]
    public void DisassemblerFormatsOperands()
    {
        byte[] code = [0x6C, 0xFF, 0x10, 0xB1, 0x40, 0xD0, 0xFE];
        Func<ushort, byte> peek = a => a - 0x1000 < code.Length ? code[a - 0x1000] : (byte)0;
        Assert.AreEqual("JMP ($10FF)", Disassembler.Disassemble(peek, 0x1000, out int len));
        Assert.AreEqual(3, len);
        Assert.AreEqual("LDA ($40),Y", Disassembler.Disassemble(peek, 0x1003, out _));
        Assert.AreEqual("BNE $1005", Disassembler.Disassemble(peek, 0x1005, out _));
    }
}
