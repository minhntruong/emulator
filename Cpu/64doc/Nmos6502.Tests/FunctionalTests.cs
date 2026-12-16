namespace Nmos6502.Tests;

/// <summary>
/// Klaus Dormann's 6502 functional test (TestPrograms/6502_functional_test.a65), using the
/// binary the project ships, built from that source with the default settings: code at $0400,
/// decimal mode tested. The program ends in a "jmp *" trap. The one at $3469 means every
/// test passed; any other trap marks the check that failed.
/// </summary>
[TestClass]
public sealed class FunctionalTests
{
    private const ushort Start = 0x0400;
    private const ushort Success = 0x3469;   // "success" macro in the listing
    private const long CycleLimit = 200_000_000; // a correct run takes about 96 million

    [TestMethod]
    [Timeout(120_000, CooperativeCancellation = true)]
    public void KlausDormannFunctionalTestPasses()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "TestPrograms");
        var ram = new Ram();
        ram.Load(0x0000, File.ReadAllBytes(Path.Combine(dir, "6502_functional_test.bin")));
        var cpu = new Cpu(ram) { PC = Start };

        ushort trap = 0;
        bool trapped = false;
        while (cpu.Cycles < CycleLimit && !cpu.Jammed)
        {
            ushort pc = cpu.PC;
            cpu.Step();
            if (cpu.PC == pc && cpu.InstructionAddress == pc)
            {
                trap = pc;
                trapped = true;
                break;
            }
        }

        Assert.IsFalse(cpu.Jammed, $"CPU jammed at ${cpu.InstructionAddress:X4}");
        Assert.IsTrue(trapped, $"no trap after {cpu.Cycles:N0} cycles, PC=${cpu.PC:X4}");
        if (trap != Success)
        {
            Assert.Fail($"Failed at trap ${trap:X4} after {cpu.Cycles:N0} cycles " +
                        $"(A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} S={cpu.S:X2} P={cpu.P:X2}).\n" +
                        ListingAround(Path.Combine(dir, "6502_functional_test.lst"), trap));
        }
    }

    /// <summary>The listing lines just before the trap, which show which check failed.</summary>
    private static string ListingAround(string listingPath, ushort address)
    {
        string[] lines = File.ReadAllLines(listingPath);
        string prefix = $"{address:x4} :";
        int index = Array.FindIndex(lines, l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return "(address not found in listing)";
        int from = Math.Max(0, index - 12);
        return string.Join("\n", lines[from..(index + 1)]);
    }
}
