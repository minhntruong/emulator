global using System;

namespace BenEater_01;

class Program
{
    static int Main()
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("This program opens a window in the console: run it without redirecting its input or output.");
            return 1;
        }

        new StepperWindow(new Computer()).Run();
        return 0;
    }
}
