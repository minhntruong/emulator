namespace Nes;

internal class Program
{
    private static void Main()
    {
        var machine = new Machine();
        machine.Reset();
        using var host = new EmulatorHost(machine);

        // Start paused at 3 Hz CPU speed so you can single-step or inspect right away
        host.SetTargetCpuHz(3.0);
        host.SetPaused(true);
        host.Start();

        PrintHelp();

        while (true)
        {
            Console.Write("> ");
            string? line = Console.ReadLine()?.Trim().ToLowerInvariant();
            if (line is null)
                return; // end of input (Ctrl+Z or a closed pipe); "using" stops the host

            if (line.Length == 0)
                continue;

            switch (line)
            {
                case "q" or "quit" or "exit":
                    host.Stop();
                    return;

                case "p" or "pause":
                    bool nextPaused = !machine.Clock.IsPaused;
                    host.SetPaused(nextPaused);
                    Console.WriteLine(nextPaused
                        ? "Paused."
                        : $"Running at {machine.Clock.TargetCpuHz:N2} Hz CPU ({machine.Clock.TargetMasterHz:N0} Hz master).");
                    break;

                case "3" or "3hz":
                    host.SetTargetCpuHz(3.0);
                    host.SetPaused(false);
                    Console.WriteLine("Switched to 3 Hz CPU (36 Hz master).");
                    break;

                case "1" or "1mhz":
                    host.SetTargetCpuHz(1_000_000.0);
                    host.SetPaused(false);
                    Console.WriteLine("Switched to 1 MHz CPU (12,000,000 Hz master).");
                    break;

                case "n" or "ntsc":
                    host.SetFullNtscSpeed();
                    host.SetPaused(false);
                    Console.WriteLine($"Switched to full NTSC ({Clock.MasterClockHz:N0} Hz master).");
                    break;

                case "i" or "inst" or "instruction":
                    host.RequestSingleInstruction();
                    Thread.Sleep(20);
                    PrintSnapshot(machine);
                    break;

                case "c" or "cycle":
                    host.RequestSingleCpuCycle();
                    Thread.Sleep(20);
                    PrintSnapshot(machine);
                    break;

                case "d" or "dot":
                    host.RequestSinglePpuDot();
                    Thread.Sleep(20);
                    PrintSnapshot(machine);
                    break;

                case "l" or "line" or "scanline":
                    host.RequestSingleScanline();
                    Thread.Sleep(20);
                    PrintSnapshot(machine);
                    break;

                case "f" or "frame":
                    host.RequestSingleFrame();
                    Thread.Sleep(20);
                    PrintSnapshot(machine);
                    break;

                case "s" or "status" or "state":
                    PrintSnapshot(machine);
                    break;

                case "h" or "help" or "?":
                    PrintHelp();
                    break;

                default:
                    Console.WriteLine("Unknown command. Type 'h' for commands.");
                    break;
            }
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            Step commands (pauses after step):
              i       Step 1 CPU instruction
              c       Step 1 CPU cycle (12 master ticks / 3 PPU dots)
              d       Step 1 PPU dot (4 master ticks)
              l       Step 1 PPU scanline (341 dots)
              f       Step 1 frame (to VBlank start)

            Run / clock commands:
              3       Run at 3 Hz CPU
              1       Run at 1 MHz CPU
              n       Run at full NTSC (21.477272 MHz master)
              p       Toggle pause / resume
              s       Print CPU, PPU, and Clock snapshot
              h       Show this help
              q       Quit
            """);
    }

    private static void PrintSnapshot(Machine m)
    {
        var cpu = m.Cpu;
        var ppu = m.Ppu;
        var clock = m.Clock;

        Console.WriteLine(
            $"Clock: {(clock.IsPaused ? "PAUSED" : "RUN")} | CPU={clock.TargetCpuHz:N2} Hz | Master={clock.TargetMasterHz:N0} Hz (budget={clock.MasterTickBudget:F1}) | " +
            $"PPU: SL={ppu.Scanline} Dot={ppu.Dot} NMI={ppu.NmiAsserted}");

        Console.WriteLine(
            $"CPU Op=${cpu.Opcode:X2} at ${cpu.InstructionAddress:X4}{(cpu.AtInstructionBoundary ? " (done)" : "")} PC=${cpu.PC:X4} A=${cpu.A:X2} X=${cpu.X:X2} Y=${cpu.Y:X2} S=${cpu.S:X2} | " +
            $"Next bus cycle: {(cpu.IsWriteCycle ? $"write ${cpu.DataBus:X2} to" : "read")} ${cpu.AddressBus:X4} | " +
            $"Flags: {(cpu.N ? 'N' : '-')}{(cpu.V ? 'V' : '-')}-{(cpu.D ? 'D' : '-')}{(cpu.I ? 'I' : '-')}{(cpu.Z ? 'Z' : '-')}{(cpu.C ? 'C' : '-')}");
    }
}