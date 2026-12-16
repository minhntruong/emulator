using System.Globalization;
using Nmos6502;

// Loads a raw binary into 64 KB of RAM and runs it until the program traps
// (an instruction that jumps or branches to itself), the CPU jams, or the cycle limit is reached.
//
//   Nmos6502.Runner <file.bin> [--load <hex>] [--start <hex>] [--reset]
//                   [--max-cycles <n>] [--trace] [--success <hex>]

if (args.Length == 0)
{
    Console.WriteLine("usage: Nmos6502.Runner <file.bin> [--load <hex>] [--start <hex>] [--reset] " +
                      "[--max-cycles <n>] [--trace] [--success <hex>]");
    return 2;
}

string path = args[0];
ushort load = 0;
ushort? start = null, success = null;
bool trace = false, reset = false;
long maxCycles = 1_000_000_000;

for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--load": load = ParseHex(args[++i]); break;
        case "--start": start = ParseHex(args[++i]); break;
        case "--success": success = ParseHex(args[++i]); break;
        case "--max-cycles": maxCycles = long.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--trace": trace = true; break;
        case "--reset": reset = true; break;
        default: Console.Error.WriteLine($"unknown option {args[i]}"); return 2;
    }
}

var ram = new Ram();
ram.Load(load, File.ReadAllBytes(path));
var cpu = new Cpu(ram);

if (reset) cpu.Reset();
else cpu.PC = start ?? load;
if (start is { } s) cpu.PC = s;

var stopwatch = System.Diagnostics.Stopwatch.StartNew();
string reason = "cycle limit reached";
while (cpu.Cycles < maxCycles)
{
    if (trace)
    {
        string text = Disassembler.Disassemble(a => ram.Memory[a], cpu.PC, out _);
        Console.WriteLine($"{cpu.PC:X4}  {text,-16} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} " +
                          $"S={cpu.S:X2} P={cpu.P:X2} CYC={cpu.Cycles}");
    }

    ushort before = cpu.PC;
    cpu.Step();
    if (cpu.Jammed) { reason = $"JAM at ${cpu.InstructionAddress:X4}"; break; }
    if (cpu.PC == before && cpu.InstructionAddress == before)
    {
        reason = $"trap at ${before:X4}";
        break;
    }
}
stopwatch.Stop();

Console.WriteLine($"Stopped: {reason}");
Console.WriteLine($"A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} S={cpu.S:X2} P={cpu.P:X2} PC={cpu.PC:X4}");
Console.WriteLine($"{cpu.Cycles:N0} cycles in {stopwatch.Elapsed.TotalSeconds:F2} s " +
                  $"({cpu.Cycles / Math.Max(stopwatch.Elapsed.TotalSeconds, 1e-9) / 1e6:F1} MHz)");

if (success is { } ok)
{
    bool passed = cpu.PC == ok;
    Console.WriteLine(passed ? "PASS" : $"FAIL (expected trap at ${ok:X4})");
    return passed ? 0 : 1;
}
return 0;

static ushort ParseHex(string text) =>
    ushort.Parse(text.TrimStart('$').Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                 NumberStyles.HexNumber, CultureInfo.InvariantCulture);
