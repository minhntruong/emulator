using System.IO;
using System.Text;
using NesRef.Host;

namespace NesRef;

public static class Program
{
    // Usage:
    //   NesRef [rom.nes]                 run with the MonoGame front end
    //   NesRef --overscan rom.nes        same, showing the top and bottom 8 lines a TV would hide (F4 toggles)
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

        bool showOverscan = args.Contains("--overscan");
        var argRom = args.FirstOrDefault(a => a != "--overscan");
        if (argRom == null)
        {
            Console.WriteLine("ROM not provided");
            return 0;
        }

        var romPath = SearchForRom(argRom);

        if (romPath == null)
        {
            Console.WriteLine($"ROM not found: {argRom}");
            return 0;
        }

        Console.WriteLine($"Running {romPath}");

        using var game = new NesGame(romPath, showOverscan);
        game.Run();

        Environment.Exit(0);

        return 0;
    }

    private static string[] RomFolders =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ROMs")
    ];

    private static IEnumerable<string> GetRomFolders()
    {
        var currentDirectory = Environment.CurrentDirectory;
        var currentPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        yield return currentDirectory;
        foreach (var folder in RomFolders)
        {
            var folderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder, currentDirectory));
            if (!string.Equals(folderPath, currentPath, pathComparison))
                yield return folder;
        }
    }

    private record struct RomEntry(string Name, string Ext, string Path);

    private static RomEntry[] BuildRomsList()
    {
        var roms = new List<RomEntry>();
        foreach (var folder in GetRomFolders())
        {
            if (!Directory.Exists(folder))
                continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.nes", SearchOption.AllDirectories))
            {
                roms.Add(new RomEntry(Path.GetFileNameWithoutExtension(file), Path.GetExtension(file), file));
            }
        }
        return roms.ToArray();
    }

    private static string? SearchForRom(string romPath)
    {
        var hasPathCharacters = 
            romPath.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0;

        if (hasPathCharacters)
        {
            var fullPath = Path.GetFullPath(romPath);

            if (File.Exists(fullPath))
                return fullPath;

            throw new FileNotFoundException($"ROM not found: {romPath}");
        }

        var ext = Path.GetExtension(romPath);
        var name = Path.GetFileNameWithoutExtension(romPath);

        var roms = BuildRomsList();

        string? closest = null;
        string? exact = null;
        
        foreach (var rom in roms)
        {
            if (string.Equals(name, rom.Name, StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(ext, rom.Ext, StringComparison.OrdinalIgnoreCase))
                {
                    exact = rom.Path;
                    break;
                }
                else
                {
                    if (closest == null)
                       closest = rom.Path;
                }
            }
            else if (rom.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                if (closest == null)
                    closest = rom.Path;
            }
        }

        if (exact != null)
            return exact;

        if (closest != null)
            return closest;

        return null;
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
