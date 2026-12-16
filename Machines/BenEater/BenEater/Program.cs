using BenEater;
using FluentAssembler;   // Disassembler

// Ben Eater's 6502 computer in the console.
//
//   dotnet run                    "Hello, world!" (Ben's version with lcd_wait), built in
//   dotnet run -- a.out           a 32K ROM image from vasm (-Fbin -dotdir)
//   dotnet run -- a.out --4bit    the LCD wired in 4-bit mode on port B
//   dotnet run -- --cycles N      run N cycles, print the LCD once and stop
//   dotnet run -- --trace N       print the first N instructions as they run (CYC: at their decode)
//   dotnet run -- --run           open the window running at 1 MHz instead of paused
//   dotnet run -- --webview [page.html] [url]   show the LCD in a browser page (default: hd44780-webview.html)
//
// Interactive, it opens a ConsoleGUI window paused in single-step mode, with buttons (mouse)
// and keys: Space/S step one clock cycle, Enter/I step one instruction, G run/pause at 1 MHz,
// B press/release the button on CA1, R reset, Q quit.

const string DefaultWebviewHtmlPath = "hd44780-webview.html";

string? romPath = null;
long? cycleLimit = null;
int traceCount = 0;
bool startRunning = false;
var wiring = LcdWiring.EightBit;
string? webviewHtmlPath = null;
string webviewUrl = "http://localhost:8080/";

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--cycles": cycleLimit = long.Parse(args[++i]); break;
        case "--trace": traceCount = int.Parse(args[++i]); break;
        case "--run": startRunning = true; break;
        case "--4bit": wiring = LcdWiring.FourBitPortB; break;
        case "--webview":
            webviewHtmlPath = DefaultWebviewHtmlPath;
            if (i + 1 < args.Length && args[i + 1].EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                webviewHtmlPath = args[++i];
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) webviewUrl = args[++i];
            }
            break;
        default:
            if (args[i].StartsWith("--")) { Console.Error.WriteLine($"unknown option {args[i]}"); return 2; }
            romPath = args[i];
            break;
    }
}

var computer = romPath is null
    ? new BenEaterComputer(BenEaterRoms.HelloWorld("Hello, Minh!"), wiring)
    : BenEaterComputer.FromBinFile(romPath, wiring);

LcdWebView? webView = null;
if (webviewHtmlPath is not null)
{
    webView = new LcdWebView(webviewHtmlPath, webviewUrl);
    webView.Start();
}

Console.OutputEncoding = System.Text.Encoding.UTF8;

for (int i = 0; i < traceCount; i++)
{
    computer.StepInstruction();
    var cpu = computer.Cpu;
    ushort at = computer.InstructionAddress;
    string text = Disassembler.Disassemble(computer.Peek, at, out _);
    Console.WriteLine($"{at:X4}  {text,-16} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} " +
                      $"S={cpu.S:X2} P={cpu.P:X2} CYC={computer.Cycles}");
}

string Frame()
{
    var cpu = computer.Cpu;
    return "+----------------+\n" +
           $"|{computer.Lcd.Line(0)}|\n" +
           $"|{computer.Lcd.Line(1)}|\n" +
           "+----------------+\n" +
           $"PC={cpu.PC:X4} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} S={cpu.S:X2} P={cpu.P:X2}  " +
           $"{computer.Cycles:N0} cycles   \n" +
           "B: button   R: reset   Q: quit";
}

if (cycleLimit is long limit || Console.IsOutputRedirected || Console.IsInputRedirected)
{
    computer.Run(cycleLimit ?? 1_000_000);
    webView?.Update(computer.Lcd);
    Console.WriteLine(Frame());
    webView?.Dispose();
    return 0;
}

// Interactive: the ConsoleGUI window, starting paused in single-step mode.
try
{
    new StepperGui(computer, webView, startRunning).Run();
}
finally
{
    webView?.Dispose();
}
return 0;
