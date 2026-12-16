using Arlet.Cpu6502;

namespace BenEater.Tests;

/// <summary>ADC and SBC with D set, with the core's decimal mode on (a 6502) and off (the NES's 2A03).</summary>
[TestClass]
public class ArletDecimalModeTests
{
    private const byte Adc = 0x69, Sbc = 0xE9;

    /// <summary>Runs SED, SEC/CLC, LDA #a, then ADC/SBC #m, and returns the CPU afterwards.</summary>
    private static Cpu Run(bool decimalEnabled, byte opcode, int a, int m, bool carry)
    {
        var cpu = new Cpu { DecimalEnabled = decimalEnabled };
        byte[] program = { 0xF8, carry ? (byte)0x38 : (byte)0x18, 0xA9, (byte)a, opcode, (byte)m };

        byte Read(ushort address) => address switch
        {
            0xFFFC => 0x00,
            0xFFFD => 0x80,
            >= 0x8000 and < 0x8006 => program[address - 0x8000],
            _ => 0xEA,   // NOP
        };

        byte di = 0;
        for (int i = 0; i < 20; i++)   // 7 for the reset, 8 for the program, the rest to commit the result
        {
            cpu.Tick(di, irq: false, nmi: false, rdy: true, reset: i == 0);
            di = Read(cpu.AB);
        }
        return cpu;
    }

    [TestMethod]
    public void DecimalIsOnByDefault() => Assert.IsTrue(new Cpu().DecimalEnabled);

    [TestMethod]
    public void Enabled_AdcAndSbc_AreBcd_ForAllDecimalOperands()
    {
        for (int x = 0; x < 100; x++)
        for (int y = 0; y < 100; y++)
        for (int c = 0; c < 2; c++)
        {
            int a = x / 10 << 4 | x % 10, m = y / 10 << 4 | y % 10;

            int sum = x + y + c;
            var cpu = Run(true, Adc, a, m, c == 1);
            Assert.AreEqual((sum / 10 % 10) << 4 | sum % 10, cpu.A, $"{x} + {y} + {c}");
            Assert.AreEqual(sum > 99, cpu.C, $"carry of {x} + {y} + {c}");

            int difference = x - y - (1 - c);
            int wrapped = (difference + 100) % 100;
            cpu = Run(true, Sbc, a, m, c == 1);
            Assert.AreEqual(wrapped / 10 << 4 | wrapped % 10, cpu.A, $"{x} - {y} - {1 - c}");
            Assert.AreEqual(difference >= 0, cpu.C, $"carry of {x} - {y} - {1 - c}");
        }
    }

    [TestMethod]
    public void Disabled_AdcAndSbc_AreBinary_ForAllOperands()
    {
        for (int a = 0; a < 256; a++)
        for (int m = 0; m < 256; m++)
        for (int c = 0; c < 2; c++)
        {
            Check(Adc, a, m, c, a + m + c, m);
            Check(Sbc, a, m, c, a + (m ^ 0xFF) + c, m ^ 0xFF);
        }

        static void Check(byte opcode, int a, int m, int c, int sum, int added)
        {
            var cpu = Run(false, opcode, a, m, c == 1);
            string what = $"opcode {opcode:X2}, A={a:X2}, M={m:X2}, C={c}";
            Assert.AreEqual((byte)sum, cpu.A, what);
            Assert.AreEqual(sum > 0xFF, cpu.C, "C: " + what);
            Assert.AreEqual((byte)sum == 0, cpu.Z, "Z: " + what);
            Assert.AreEqual((sum & 0x80) != 0, cpu.N, "N: " + what);
            Assert.AreEqual((~(a ^ added) & (a ^ sum) & 0x80) != 0, cpu.V, "V: " + what);
            Assert.IsTrue(cpu.D, "SED still sets D");
        }
    }

    /// <summary>ADC and SBC must use the D flag that the instruction just before them set.</summary>
    [TestMethod]
    // A = $48, operand $27. ADC runs with C=0 and SBC with C=1.
    [DataRow("SED; ADC", new byte[] { 0xD8, 0x18, 0xA9, 0x48, 0xF8, 0x69, 0x27 }, 0x75)]
    [DataRow("CLD; ADC", new byte[] { 0xF8, 0x18, 0xA9, 0x48, 0xD8, 0x69, 0x27 }, 0x6F)]
    [DataRow("SED; SBC", new byte[] { 0xD8, 0x38, 0xA9, 0x42, 0xF8, 0xE9, 0x27 }, 0x15)]
    [DataRow("CLD; SBC", new byte[] { 0xF8, 0x38, 0xA9, 0x42, 0xD8, 0xE9, 0x27 }, 0x1B)]
    // PLP pulls a P with only D set, or with nothing set; then $08 + $05.
    [DataRow("PLP (D=1); ADC", new byte[] { 0xD8, 0xA9, 0x08, 0x48, 0x28, 0x69, 0x05 }, 0x13)]
    [DataRow("PLP (D=0); ADC", new byte[] { 0xF8, 0xA9, 0x00, 0x48, 0xA9, 0x08, 0x28, 0x69, 0x05 }, 0x0D)]
    public void AdcAndSbc_SeeAChangeOfD_ByThePreviousInstruction(string what, byte[] program, int expected)
    {
        var memory = new byte[0x10000];
        Array.Fill(memory, (byte)0xEA);   // NOP
        program.CopyTo(memory, 0x8000);
        memory[0xFFFC] = 0x00;
        memory[0xFFFD] = 0x80;

        var cpu = new Cpu();
        byte di = 0;
        for (int i = 0; i < 60; i++)
        {
            cpu.Tick(di, irq: false, nmi: false, rdy: true, reset: i == 0);
            if (cpu.WE) memory[cpu.AB] = cpu.DO;
            di = memory[cpu.AB];
        }
        Assert.AreEqual((byte)expected, cpu.A, what);
    }
}
