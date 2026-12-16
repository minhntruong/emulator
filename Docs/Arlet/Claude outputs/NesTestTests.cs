using Cpu6502.Arlet;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Cpu6502.Tests;

// nestest (Kevin Horton): a NES test ROM that exercises the 6502 and logs the CPU state before
// every instruction. Run from $C000 ("automation"), it needs no PPU, and nestest.log is the
// reference trace of a correct CPU.
//
// The core under test is Arlet's, which has the documented opcodes only, so these tests use the
// first 5,003 lines of the log: everything before the first undocumented opcode.
//
// Two differences from a NES that matter here:
//  - nestest.log also counts PPU dots, which a bare CPU has nothing to compare with. We compare
//    CPU cycles (CYC) only.
//  - The NES's CPU has no decimal mode. nestest sets the D flag and then runs ADC and SBC (first
//    at log line 230) and expects binary results, but Arlet's core, like a 6502, does BCD arithmetic
//    when D is set. So the tests run the core with decimalMode: false, an option added to the
//    translation; the default is the behaviour of the Verilog.
[TestClass]
public class NesTestTests
{
    private const string NesFile = "nestest.nes";
    private const string LogFile = "nestest.log";

    private static byte[] _rom = Array.Empty<byte>();
    private static List<NesTestLogLine> _log = new();

    [ClassInitialize]
    public static void Load(TestContext _)
    {
        _rom = File.ReadAllBytes(NesFile);
        _log = NesTestLog.ReadOfficialLines(LogFile);
    }

    private static string Describe(NesTestLogLine l) =>
        $"{l.Pc:X4}  A:{l.A:X2} X:{l.X:X2} Y:{l.Y:X2} P:{l.P:X2} SP:{l.Sp:X2} CYC:{l.Cyc}";

    [TestMethod]
    public void TheLogHasTheOfficialPartOfTheTest()
    {
        // 5,003 lines before the first undocumented opcode (line 5004 is "*NOP $A9").
        Assert.AreEqual(5003, _log.Count);
        Assert.AreEqual((ushort)0xC000, _log[0].Pc);
        Assert.AreEqual(7, _log[0].Cyc);
    }

    [TestMethod]
    public void StartsInTheAutomationState()
    {
        // The first line of nestest.log: PC=$C000, A=X=Y=0, P=$24, SP=$FD, and 7 cycles used by the reset.
        // After its own reset sequence, the core must be in that state.
        var first = NesTestMachine.Instructions(NesTestMachine.Create(_rom)).First();

        Assert.AreEqual(_log[0].Pc, first.Pc, "PC");
        Assert.AreEqual(_log[0].A, first.A, "A");
        Assert.AreEqual(_log[0].X, first.X, "X");
        Assert.AreEqual(_log[0].Y, first.Y, "Y");
        Assert.AreEqual(_log[0].P, first.P, "P");
        Assert.AreEqual(_log[0].Sp, first.Sp, "SP");
    }

    [TestMethod]
    public void EveryOfficialInstructionStartsWithTheRegistersOfTheLog()
    {
        var errors = new List<string>();
        var ours = NesTestMachine.Instructions(NesTestMachine.Create(_rom)).Take(_log.Count).ToList();

        Assert.AreEqual(_log.Count, ours.Count, "the program ended before the end of the log");

        for (int i = 0; i < _log.Count; i++)
        {
            var want = _log[i];
            var got = ours[i];
            if (got.Pc != want.Pc || got.A != want.A || got.X != want.X ||
                got.Y != want.Y || got.P != want.P || got.Sp != want.Sp)
            {
                errors.Add($"log line {want.Number}: {want.Text}\n" +
                           $"    expected {Describe(want)}\n" +
                           $"    got      {got}");
                if (errors.Count == 5)
                    break;      // the first mistakes are the useful ones; the rest follow from them
            }
        }

        Assert.AreEqual(0, errors.Count, "the CPU left the path of the log:\n" + string.Join("\n", errors));
    }

    [TestMethod]
    public void EveryOfficialInstructionTakesTheSameNumberOfCyclesAsTheLog()
    {
        // The log counts 7 cycles for the reset, and then the cycles of each instruction.
        var errors = new List<string>();
        var ours = NesTestMachine.Instructions(NesTestMachine.Create(_rom)).Take(_log.Count).ToList();

        Assert.AreEqual(_log.Count, ours.Count, "the program ended before the end of the log");

        for (int i = 0; i < _log.Count; i++)
        {
            long cyc = 7 + (ours[i].Cycle - ours[0].Cycle);
            if (cyc != _log[i].Cyc)
            {
                errors.Add($"log line {_log[i].Number}: {_log[i].Text}\n" +
                           $"    expected CYC:{_log[i].Cyc}, got CYC:{cyc}");
                if (errors.Count == 5)
                    break;      // after the first difference all the later counts are off by the same amount
            }
        }

        Assert.AreEqual(0, errors.Count, "the cycle count left the log:\n" + string.Join("\n", errors));
    }

    [TestMethod]
    public void TheRomReportsNoErrors_AtLocations02And03()
    {
        // The ROM puts the result of its tests at $02 and $03: 0 is "all tests pass", and any other
        // number says which test failed last. It only writes them when one of its own checks fails,
        // so a 0 means something only if the program ran to the end of the official part: a CPU
        // that has lost its way never gets to the checks. The comparison with the log above is the
        // strict test; this one is what the ROM itself concludes.
        var computer = NesTestMachine.Create(_rom);
        var ours = NesTestMachine.Instructions(computer).Take(_log.Count).ToList();

        Assert.AreEqual(_log.Count, ours.Count, "the program ended before the end of the log");
        Assert.AreEqual(_log[^1].Pc, ours[^1].Pc, "the program did not reach the end of the official tests");
        Assert.AreEqual(0, computer.Memory[0x0002], "error byte at $02");
        Assert.AreEqual(0, computer.Memory[0x0003], "error byte at $03");
    }
}
