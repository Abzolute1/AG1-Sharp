using System.Collections;
using System.CommandLine;

namespace Ag1.Probe;

/// <summary>
/// <c>env</c>: prints every environment variable the process was given, one <c>name=value</c> per line in name
/// order, then its current directory. The launcher tests use it to prove that a contained child sees only the
/// constructed environment (design spec AC-2.04).
/// </summary>
internal static class EnvironmentCommand
{
    public static Command Create()
    {
        var command = new Command("env", "Print the environment and the current directory.");
        command.SetAction(_ => Run());
        return command;
    }

    private static int Run()
    {
        var variables = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            variables[(string)entry.Key] = (string?)entry.Value ?? string.Empty;
        }

        foreach (KeyValuePair<string, string> variable in variables)
        {
            Console.Out.WriteLine($"{variable.Key}={variable.Value}");
        }

        Console.Out.WriteLine($"CWD {Environment.CurrentDirectory}");
        return 0;
    }
}
