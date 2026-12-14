using System.CommandLine;
using System.Globalization;

namespace Ag1.Probe;

/// <summary>
/// <c>exec --file &lt;path&gt; [--arguments &lt;text&gt;]</c>: starts the file as any program in the container would and
/// prints <c>STARTED exit:&lt;code&gt;</c> once it has ended, or <c>REFUSED &lt;error&gt;</c> when the system does not start
/// it. Exit code 0 means it was started, 1 that it was refused. The containment tests run it against a program in the
/// workspace: the read-only tier reads it and may not run it (plan audit 2026-12-02, C10).
/// </summary>
internal static class ExecCommand
{
    private const int ChildWaitMs = 30_000;

    public static Command Create()
    {
        var file = new Option<string>("--file") { Description = "The program to start.", Required = true };
        var arguments = new Option<string>("--arguments") { Description = "Its arguments, as one command-line text." };
        var command = new Command("exec", "Start a program and report whether the system let it start.");
        command.Options.Add(file);
        command.Options.Add(arguments);
        command.SetAction(parseResult => Run(parseResult.GetValue(file)!, parseResult.GetValue(arguments)));
        return command;
    }

    private static int Run(string file, string? arguments)
    {
        using ChildProcess? child = ChildProcess.Start($"\"{file}\" {arguments}", default, out int error);
        if (child is null)
        {
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"REFUSED {error}"));
            return 1;
        }

        int? exit = child.WaitForExit(ChildWaitMs);
        if (exit is null)
        {
            child.Kill();
        }

        Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"STARTED exit:{exit?.ToString(CultureInfo.InvariantCulture) ?? "none"}"));
        return 0;
    }
}
