using Xa65;

namespace Xa65.Cli;

/// <summary>
/// A minimal command-line front end for the <see cref="Assembler"/> and
/// <see cref="Linker"/>, loosely modeled after the xa65 toolchain's
/// xa (assembler) + xl (linker) workflow combined into a single step.
///
/// Usage:
///   xa65 -o output.bin file1.a65 [file2.a65 ...]
///   xa65 -o output.bin -org 0x1000 file.a65
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args.Any(a => a is "-h" or "--help"))
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        string? outputPath = null;
        int originAddress = 0;
        var inputFiles = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o":
                    if (++i >= args.Length)
                    {
                        Console.Error.WriteLine("Error: -o requires a file name");
                        return 1;
                    }

                    outputPath = args[i];
                    break;

                case "-org":
                    if (++i >= args.Length)
                    {
                        Console.Error.WriteLine("Error: -org requires an address");
                        return 1;
                    }

                    originAddress = ParseAddress(args[i]);
                    break;

                default:
                    inputFiles.Add(args[i]);
                    break;
            }
        }

        if (inputFiles.Count == 0)
        {
            Console.Error.WriteLine("Error: no input files specified");
            return 1;
        }

        outputPath ??= Path.ChangeExtension(inputFiles[0], ".bin");

        try
        {
            var modules = new List<ObjectModule>();
            var assembler = new Assembler();
            foreach (string inputFile in inputFiles)
            {
                string source = File.ReadAllText(inputFile);
                ObjectModule module = assembler.Assemble(source, originAddress);
                modules.Add(module);
                Console.WriteLine($"Assembled {inputFile}: {module.Bytes.Length} byte(s) at 0x{module.OriginAddress:X4}");
            }

            LinkedProgram program = Linker.Link(modules);
            File.WriteAllBytes(outputPath, program.Bytes);
            Console.WriteLine($"Linked output written to {outputPath}: {program.Bytes.Length} byte(s) at 0x{program.BaseAddress:X4}");
            return 0;
        }
        catch (AssemblerException ex)
        {
            Console.Error.WriteLine($"Assembler error: {ex.Message}");
            return 1;
        }
        catch (LinkerException ex)
        {
            Console.Error.WriteLine($"Linker error: {ex.Message}");
            return 1;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"I/O error: {ex.Message}");
            return 1;
        }
    }

    private static int ParseAddress(string text)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return Convert.ToInt32(text[2..], 16);
        }

        if (text.StartsWith('$'))
        {
            return Convert.ToInt32(text[1..], 16);
        }

        return int.Parse(text);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("xa65 - minimal 6502 assembler/linker");
        Console.WriteLine();
        Console.WriteLine("Usage: xa65 [-o output.bin] [-org address] file1.a65 [file2.a65 ...]");
        Console.WriteLine();
        Console.WriteLine("  -o <file>     output binary file (default: <first input>.bin)");
        Console.WriteLine("  -org <addr>   default origin address if source has no .org/*= (default: 0)");
    }
}
