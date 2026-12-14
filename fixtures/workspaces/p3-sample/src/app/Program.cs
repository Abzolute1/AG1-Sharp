using System;

namespace Tally.App;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--hello")
        {
            Console.WriteLine(Greeter.Greet(args[1]));
            return 0;
        }

        var calculator = new Calculator();
        string? line;
        while ((line = Console.ReadLine()) is not null)
        {
            try
            {
                Console.WriteLine(calculator.Evaluate(line));
            }
            catch (DivideByZeroException)
            {
                Console.WriteLine("error: division by zero");
            }
        }

        return 0;
    }
}
