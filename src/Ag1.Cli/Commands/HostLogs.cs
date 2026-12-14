using System.CommandLine;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s host logs</c> (audit 2026-12-02, P4): why the Host last failed to start, if it did, and the end of its log, read from the
/// data folder itself, so that it works when the Host does not run. The log holds no secret, prompt or file content; what it shows
/// is cleaned for the terminal all the same.
/// </summary>
internal static class HostLogs
{
    private const int DefaultLines = 40;
    private const int MostLines = 10_000;

    public static Command Create(CliContext context)
    {
        var lines = new Option<int>("--lines", "-n") { Description = "How many of the log's last lines to show.", DefaultValueFactory = static _ => DefaultLines };
        var command = new Command("logs", "Show the end of the Host's log, and why it last failed to start if it did.");
        command.Options.Add(lines);
        command.SetAction(parsed => Show(context, parsed.GetValue(lines)));
        return command;
    }

    /// <summary>Writes the start error and the last <paramref name="count"/> lines of the log; fails when there is neither.</summary>
    public static int Show(CliContext context, int count)
    {
        if (count is < 1 or > MostLines)
        {
            context.Terminal.WriteError($"ag1s: --lines is 1 to {MostLines}.");
            return ExitCodes.Usage;
        }

        if (context.LogDirectory is not { } folder)
        {
            context.Terminal.WriteError("ag1s: where the Host keeps its log is not known here. Run ag1s from where it is installed, or look in %LOCALAPPDATA%\\AG1Sharp.");
            return ExitCodes.Failure;
        }

        string current = Path.Combine(folder, HostEnvironment.LogFileName);
        bool failed = false;
        if (Read(Path.Combine(folder, HostEnvironment.StartErrorFileName)) is { Count: > 0 } said)
        {
            context.Terminal.Write("The Host's last start failed:\n");
            foreach (string line in said)
            {
                context.Terminal.Write("  " + Sanitizer.Clean(line) + "\n");
            }

            context.Terminal.Write("\n");
            failed = true;
        }

        List<string> tail = Read(current) ?? [];
        if (tail.Count < count && Read(Path.Combine(folder, "host.1.log")) is { } older)
        {
            tail.InsertRange(0, older);
        }

        if (tail.Count == 0)
        {
            context.Terminal.WriteError($"ag1s: the Host has written no log in {folder} yet.");
            return failed ? ExitCodes.Success : ExitCodes.Failure;
        }

        context.Terminal.Write($"{current}:\n");
        foreach (string line in tail.Skip(Math.Max(0, tail.Count - count)))
        {
            context.Terminal.Write(Sanitizer.Clean(line) + "\n");
        }

        return ExitCodes.Success;
    }

    /// <summary>The lines of a file the Host may be writing; null when it is not there or cannot be read.</summary>
    private static List<string>? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return [.. reader.ReadToEnd().Split('\n').Select(static line => line.TrimEnd('\r')).Where(static line => line.Length > 0)];
        }
        catch (Exception absent) when (absent is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
