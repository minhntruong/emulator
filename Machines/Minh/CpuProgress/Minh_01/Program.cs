namespace Minh_01;

// Ben Eater's 6502, video 1: the processor alone, with NOP (0xEA) wired to its data pins
internal class Program
{
    static int Main()
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("This program reads keys from the console: run it without redirecting its input.");
            return 1;
        }

        var stepper = new Stepper(new Computer(new Minh6502_00.Cpu()));
        stepper.Run(new StepperConsoleView(stepper));
        return 0;
    }
}
