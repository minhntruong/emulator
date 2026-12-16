using System.Globalization;
using System.Text.RegularExpressions;
using Cpu6502.Arlet;

namespace Cpu6502.Tests;

/// <summary>One line of nestest.log: the state of the CPU just before the instruction at Pc runs.</summary>
public sealed record NesTestLogLine(int Number, ushort Pc, byte A, byte X, byte Y, byte P, byte Sp, int Cyc, string Text);

/// <summary>Reads nestest.log, the reference trace of Kevin Horton's nestest ROM.</summary>
public static class NesTestLog
{
    private static readonly Regex Fields = new(
        @"^(?<pc>[0-9A-F]{4})\s.*?A:(?<a>[0-9A-F]{2}) X:(?<x>[0-9A-F]{2}) Y:(?<y>[0-9A-F]{2}) " +
        @"P:(?<p>[0-9A-F]{2}) SP:(?<sp>[0-9A-F]{2}).*CYC:(?<cyc>\d+)\s*$",
        RegexOptions.Compiled);

    /// <summary>
    /// The lines of the log that use only documented opcodes: from the start up to the first
    /// undocumented one (the log marks those with a '*' in front of the mnemonic, at column 15).
    /// The core under test only has the documented instructions.
    /// </summary>
    public static List<NesTestLogLine> ReadOfficialLines(string path)
    {
        var lines = new List<NesTestLogLine>();
        int number = 0;
        foreach (var text in File.ReadLines(path))
        {
            number++;
            if (text.Length > 15 && text[15] == '*')
                break;

            var m = Fields.Match(text);
            if (!m.Success)
                throw new FormatException($"nestest.log line {number} is not in the expected format: {text}");

            lines.Add(new NesTestLogLine(
                number,
                ushort.Parse(m.Groups["pc"].Value, NumberStyles.HexNumber),
                byte.Parse(m.Groups["a"].Value, NumberStyles.HexNumber),
                byte.Parse(m.Groups["x"].Value, NumberStyles.HexNumber),
                byte.Parse(m.Groups["y"].Value, NumberStyles.HexNumber),
                byte.Parse(m.Groups["p"].Value, NumberStyles.HexNumber),
                byte.Parse(m.Groups["sp"].Value, NumberStyles.HexNumber),
                int.Parse(m.Groups["cyc"].Value, CultureInfo.InvariantCulture),
                text.TrimEnd()));
        }
        return lines;
    }
}

/// <summary>The state of the core at the start of an instruction.</summary>
public readonly record struct NesTestSnapshot(ushort Pc, byte A, byte X, byte Y, byte P, byte Sp, long Cycle)
{
    public override string ToString() =>
        $"{Pc:X4}  A:{A:X2} X:{X:X2} Y:{Y:X2} P:{P:X2} SP:{Sp:X2} cycle {Cycle}";
}

/// <summary>
/// Runs the nestest ROM on the Arlet core, and reports the state before each instruction,
/// so that it can be compared with the line of nestest.log for that instruction.
/// </summary>
public static class NesTestMachine
{
    private const int HeaderSize = 16;
    private const int PrgSize = 16 * 1024;

    /// <summary>
    /// nestest.nes is a 16-byte header, 16 KB of program and 8 KB of graphics. The program is
    /// at $C000 (and, like a real NROM-128 cartridge, again at $8000). The NES's RAM mirrors
    /// and registers are not needed by the official part of the test.
    /// </summary>
    public static ArletComputer Create(byte[] nesFile)
    {
        if (nesFile.Length < HeaderSize + PrgSize || nesFile[0] != 'N' || nesFile[1] != 'E' || nesFile[2] != 'S' || nesFile[3] != 0x1A)
            throw new ArgumentException("not an iNES file");

        var prg = new byte[PrgSize];
        Array.Copy(nesFile, HeaderSize, prg, 0, PrgSize);

        // Two things nestest expects of the NES's CPU that the Verilog core does differently:
        //  - no decimal arithmetic: it sets the D flag and then runs ADC and SBC, expecting binary results;
        //  - the NMOS bug of JMP ($02FF), which takes the high byte of the target from $0200, not $0300.
        var computer = new ArletComputer(decimalMode: false, nmosJmpIndirectBug: true);
        computer.Load(0x8000, prg);
        computer.Load(0xC000, prg);

        // "Automation": the test starts at $C000, not at the reset vector of the cartridge ($C004).
        computer.Memory[0xFFFC] = 0x00;
        computer.Memory[0xFFFD] = 0xC0;
        return computer;
    }

    /// <summary>
    /// Reset the core, then return the state at the start of each instruction, in order.
    ///
    /// The core reads an opcode in the cycle before DECODE, and writes the result of the
    /// previous instruction at the end of the DECODE cycle. So the registers are complete
    /// after the clock edge of DECODE, and the instruction is at PC-1 (the opcode was fetched
    /// from there, and PC is already past it). P bit 4 does not exist in the register; it only
    /// shows when P is pushed, so it is cleared here, as nestest.log does.
    /// </summary>
    public static IEnumerable<NesTestSnapshot> Instructions(ArletComputer computer, long maxCycles = 5_000_000)
    {
        var cpu = computer.Cpu;
        computer.Reset(8);

        bool wasDecode = false;
        while (computer.Cycles < maxCycles)
        {
            bool atStart = cpu.State == ArletState.DECODE && !wasDecode;
            wasDecode = cpu.State == ArletState.DECODE;
            ushort pc = (ushort)(cpu.PC - 1);
            long cycle = computer.Cycles;

            computer.Tick();

            if (atStart)
                yield return new NesTestSnapshot(pc, cpu.A, cpu.X, cpu.Y, (byte)(cpu.P & 0xEF), cpu.S, cycle);
        }

        throw new TimeoutException($"the program was still running after {maxCycles:N0} cycles");
    }
}
