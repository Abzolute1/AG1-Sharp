namespace Ag1.ConsoleRunner;

/// <summary>
/// <c>ag1s-consolerunner [--input &lt;file&gt;] &lt;executable&gt; [arguments…]</c>: runs the executable under a pseudoconsole,
/// with this process's environment and current directory, copies everything it writes to this process's standard output,
/// and exits with its exit code; 125 when it could not be started. With <c>--input</c>, the file's lines are typed into the
/// pseudoconsole, each ended with Enter (plan revision 129, the Host's idle budget's 50-turn session).
/// </summary>
internal static class Program
{
    private const int NotStarted = 125;

    private static int Main(string[] args)
    {
        string? typed = null;
        if (args is ["--input", string file, ..])
        {
            typed = File.ReadAllText(file).ReplaceLineEndings("\r");
            args = args[2..];
        }

        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: ag1s-consolerunner [--input <file>] <executable> [arguments...]");
            return NotStarted;
        }

        using Stream output = Console.OpenStandardOutput();
        return PseudoConsoleRun.Run(args[0], args[1..], output, typed, out string? failure) ?? Fail(failure);
    }

    private static int Fail(string? failure)
    {
        Console.Error.WriteLine($"ag1s-consolerunner: {failure}");
        return NotStarted;
    }
}
