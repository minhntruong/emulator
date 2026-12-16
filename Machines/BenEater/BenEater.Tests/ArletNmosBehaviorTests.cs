using Arlet.Cpu6502;

namespace BenEater.Tests;

/// <summary>The bus cycles that differ between an NMOS 6502 (NmosBehavior on) and a 65C02 (off).</summary>
[TestClass]
public class ArletNmosBehaviorTests
{
    private const ushort Start = 0x8000;

    /// <summary>Resets the CPU, runs the program for this many cycles, and returns the bus accesses of those cycles.</summary>
    private static List<(ushort Address, bool Write, byte Value)> Run(
        bool nmos, byte[] memory, int cycles, params byte[] program)
    {
        var cpu = new Cpu { NmosBehavior = nmos };
        memory[0xFFFC] = Start & 0xFF;
        memory[0xFFFD] = Start >> 8;
        program.CopyTo(memory, Start);

        var bus = new List<(ushort, bool, byte)>();
        byte di = 0;
        for (int i = 0; i < 7 + cycles; i++)   // the reset takes 7
        {
            cpu.Tick(di, irq: false, nmi: false, rdy: true, reset: i == 0);
            if (cpu.WE) memory[cpu.AB] = cpu.DO;
            di = memory[cpu.AB];
            if (i >= 7) bus.Add((cpu.AB, cpu.WE, di));
        }
        return bus;
    }

    [TestMethod]
    public void NmosBehaviorIsOffByDefault() => Assert.IsFalse(new Cpu().NmosBehavior);

    [TestMethod]
    // zero page (5 cycles); zero page,X (6); absolute (6); absolute,X (7). X is 0.
    [DataRow(0xE6, 5, 0x42)] [DataRow(0xF6, 6, 0x42)] [DataRow(0xEE, 6, 0x42)] [DataRow(0xFE, 7, 0x42)]   // INC
    [DataRow(0xC6, 5, 0x40)] [DataRow(0xD6, 6, 0x40)] [DataRow(0xCE, 6, 0x40)] [DataRow(0xDE, 7, 0x40)]   // DEC
    [DataRow(0x06, 5, 0x82)] [DataRow(0x16, 6, 0x82)] [DataRow(0x0E, 6, 0x82)] [DataRow(0x1E, 7, 0x82)]   // ASL
    [DataRow(0x26, 5, 0x82)] [DataRow(0x36, 6, 0x82)] [DataRow(0x2E, 6, 0x82)] [DataRow(0x3E, 7, 0x82)]   // ROL, C=0
    [DataRow(0x46, 5, 0x20)] [DataRow(0x56, 6, 0x20)] [DataRow(0x4E, 6, 0x20)] [DataRow(0x5E, 7, 0x20)]   // LSR
    [DataRow(0x66, 5, 0x20)] [DataRow(0x76, 6, 0x20)] [DataRow(0x6E, 6, 0x20)] [DataRow(0x7E, 7, 0x20)]   // ROR, C=0
    public void ReadModifyWrite_WritesTheOldValueFirst_OnlyOnNmos(int opcode, int cycles, int result)
    {
        foreach (bool nmos in new[] { false, true })
        {
            var memory = new byte[0x10000];
            memory[0x0010] = 0x41;

            var bus = Run(nmos, memory, cycles, (byte)opcode, 0x10, 0x00);

            string what = $"opcode {opcode:X2}, NmosBehavior={nmos}";
            Assert.AreEqual((0x0010, false, 0x41), bus[^3], "read: " + what);
            Assert.AreEqual((0x0010, nmos, 0x41), bus[^2], "old value: " + what);
            Assert.AreEqual((0x0010, true, (byte)result), bus[^1], "result: " + what);
        }
    }

    [TestMethod]
    [DataRow(0x02FF, false, 0x0300)]   // a 65C02 carries into the next page
    [DataRow(0x02FF, true, 0x0200)]    // an NMOS 6502 wraps within it
    [DataRow(0x02FE, false, 0x02FF)]   // away from the end of a page they agree
    [DataRow(0x02FE, true, 0x02FF)]
    public void JmpIndirect_HighByteOfTheTarget(int pointer, bool nmos, int highByteAddress)
    {
        var memory = new byte[0x10000];
        memory[pointer] = 0x34;
        memory[highByteAddress] = 0x92;

        var bus = Run(nmos, memory, 6, 0x6C, (byte)pointer, (byte)(pointer >> 8));

        Assert.AreEqual((ushort)pointer, bus[3].Address, "low byte");
        Assert.AreEqual((ushort)highByteAddress, bus[4].Address, "high byte");
        Assert.AreEqual((ushort)0x9234, bus[5].Address, "the next opcode, after 5 cycles");
    }
}
