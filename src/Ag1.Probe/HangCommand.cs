using System.CommandLine;

namespace Ag1.Probe;

/// <summary>
/// <c>hang [--spawn] [--exit &lt;code&gt;]</c>: prints its process id and never exits. With <c>--spawn</c> it first
/// starts a second hanging copy of itself and prints that id too; with <c>--exit</c> it then exits with the given
/// code and leaves the copy behind. The launcher tests use it as a process tree that ignores every request to
/// stop, to prove that the whole tree is gone once its job is terminated (design spec AC-2.06).
/// </summary>
internal static class HangCommand
{
    public static Command Create()
    {
        var spawn = new Option<bool>("--spawn") { Description = "Start a second hanging process first." };
        var exit = new Option<int?>("--exit") { Description = "Exit with this code instead of hanging." };
        var command = new Command("hang", "Print the process id and never exit.");
        command.Options.Add(spawn);
        command.Options.Add(exit);
        command.SetAction(parseResult => Run(parseResult.GetValue(spawn), parseResult.GetValue(exit)));
        return command;
    }

    private static int Run(bool spawn, int? exit)
    {
        Console.Out.WriteLine($"PID {Environment.ProcessId}");
        if (spawn)
        {
            using ChildProcess? child = ChildProcess.Start($"\"{ChildProcess.OwnPath}\" hang", default, out int error);
            Console.Out.WriteLine(child is null ? $"CHILD-ERROR {error}" : $"CHILD {child.Pid}");
        }

        Console.Out.Flush();
        if (exit is { } code)
        {
            return code;
        }

        Forever();
        return 0;
    }

    /// <summary>Waits for something that never happens. Only the end of the process ends this.</summary>
    public static void Forever()
    {
        using var never = new ManualResetEventSlim(initialState: false);
        never.Wait();
    }
}
