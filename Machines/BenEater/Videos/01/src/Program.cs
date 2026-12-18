global using System;

namespace BenEater_01;

class Program
{
    static int Main(string[] args)
    {
        IProcessor cpu;
        switch (args)
        {
            case []:
            case ["--65c02"]: cpu = new Claude65C02Processor(); break;
            case ["--arlet"]: cpu = new ArletProcessor(); break;
            default:
                Console.Error.WriteLine("Usage: BenEater_01 [--65c02 | --arlet]");
                Console.Error.WriteLine("  --65c02  use the 65C02 of the Claude6502 project (default)");
                Console.Error.WriteLine("  --arlet  use the Arlet core");
                return 1;
        }

        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("This program opens a window in the console: run it without redirecting its input or output.");
            return 1;
        }

        var stepper = new Stepper(new Computer(cpu));
        stepper.Run(new StepperConsoleView(stepper));
        return 0;
    }
}
