using System.IO;
using System.Text;
using NesRef.Host;

namespace NesRef;

public static class Program
{
    // Usage:
    //   NesRef [rom.nes]                 run with the MonoGame front end
    //   NesRef --test rom.nes [seconds]  headless run of a blargg-style test ROM ($6000 status protocol)
    //   NesRef --nestest nestest.nes     headless nestest automation mode (start at $C000)
    //   NesRef --bench rom.nes [frames]  headless speed measurement
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--test")
            return RunTestRom(args[1], args.Length > 2 ? int.Parse(args[2]) : 30);
        if (args.Length >= 2 && args[0] == "--nestest")
            return RunNestest(args[1]);
        if (args.Length >= 2 && args[0] == "--bench")
            return Bench(args[1], args.Length > 2 ? int.Parse(args[2]) : 600);

        var argRom = args.FirstOrDefault();
        if (argRom == null)
        {
            Console.WriteLine("ROM not provided");
            return 0;
        }

        var romPath = SearchForRom(argRom);

        using var game = new NesGame(romPath);
        game.Run();

        Environment.Exit(0);

        return 0;
    }

    private static string[] RomFolders =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ROMs")
    ];

    private static string SearchForRom(string romPath)
    {
        if (File.Exists(romPath))
            return Path.GetFullPath(romPath);

        foreach (var folder in RomFolders)
        {
            var candidate = Path.Combine(folder, romPath);
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return romPath;
    }

    static int RunTestRom(string path, int seconds)
    {
        var nes = new NesConsole(Cartridge.Load(path));
        int frames = (int)(seconds * 60.0988);
        int resetCountdown = -1;
        bool started = false;

        for (int f = 0; f < frames; f++)
        {
            nes.RunFrame();

            bool signature = nes.Bus.Peek(0x6001) == 0xDE && nes.Bus.Peek(0x6002) == 0xB0 && nes.Bus.Peek(0x6003) == 0x61;
            if (!signature)
                continue;

            byte status = nes.Bus.Peek(0x6000);
            if (status == 0x80)
            {
                started = true;
            }
            else if (status == 0x81)
            {
                if (resetCountdown < 0)
                    resetCountdown = 12;
                else if (--resetCountdown == 0)
                {
                    nes.Reset();
                    resetCountdown = -1;
                }
            }
            else if (started)
            {
                Console.WriteLine(ReadText(nes).TrimEnd());
                Console.WriteLine($"Result: {(status == 0 ? "PASSED" : $"FAILED ({status})")}");
                return status;
            }
        }

        Console.WriteLine(ReadText(nes).TrimEnd());
        Console.WriteLine("Result: TIMEOUT");
        return 255;
    }

    static string ReadText(NesConsole nes)
    {
        var sb = new StringBuilder();
        for (ushort a = 0x6004; a < 0x7000; a++)
        {
            byte c = nes.Bus.Peek(a);
            if (c == 0)
                break;
            sb.Append((char)c);
        }
        return sb.ToString();
    }

    static int RunNestest(string path)
    {
        var nes = new NesConsole(Cartridge.Load(path));
        nes.Cpu.PC = 0xC000;
        for (int i = 0; i < 9000 && !nes.Cpu.Jammed; i++)
        {
            nes.Cpu.Step();
            if (nes.Cpu.PC == 0xC66E)
                break;
        }
        byte official = nes.Bus.Ram[2], unofficial = nes.Bus.Ram[3];
        Console.WriteLine($"nestest: $02={official:X2} $03={unofficial:X2} cycles={nes.Cpu.Cycles}");
        Console.WriteLine(official == 0 && unofficial == 0 ? "Result: PASSED" : "Result: FAILED");
        return official | unofficial;
    }

    static int Bench(string path, int frames)
    {
        var nes = new NesConsole(Cartridge.Load(path));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Span<short> scratch = stackalloc short[8192];
        for (int i = 0; i < frames; i++)
        {
            nes.RunFrame();
            nes.Apu.DrainSamples(scratch);
        }
        sw.Stop();
        Console.WriteLine($"{frames} frames in {sw.Elapsed.TotalSeconds:0.00}s = {frames / sw.Elapsed.TotalSeconds:0.0} fps");
        return 0;
    }
}
