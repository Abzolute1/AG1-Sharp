using System.Diagnostics;
using System.Text;

namespace Ag1.Gate;

/// <summary>Runs one child process in the gate environment and captures everything it prints.</summary>
internal sealed class ChildProcess
{
    private readonly IReadOnlyDictionary<string, string> _environment;
    private readonly string _workingDirectory;

    public ChildProcess(IReadOnlyDictionary<string, string> environment, string workingDirectory)
    {
        _environment = environment;
        _workingDirectory = workingDirectory;
    }

    /// <summary>Runs <paramref name="command"/> to completion and writes its output to <paramref name="outputFile"/>.</summary>
    public async Task<CommandResult> RunAsync(CommandSpec command, string outputFile, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(command.FileName)
        {
            WorkingDirectory = _workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // The child gets exactly the scrubbed environment: nothing is inherited implicitly.
        startInfo.Environment.Clear();
        foreach (KeyValuePair<string, string> variable in _environment)
        {
            startInfo.Environment[variable.Key] = variable.Value;
        }

        foreach (KeyValuePair<string, string> variable in command.Environment ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            startInfo.Environment[variable.Key] = variable.Value;
        }

        var output = new StringBuilder();
        long started = Stopwatch.GetTimestamp();
        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, line) => Append(output, line.Data);
        process.ErrorDataReceived += (_, line) => Append(output, line.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (command.Timeout is { } timeout)
        {
            deadline.CancelAfter(timeout);
        }

        bool expired = false;
        try
        {
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // A grandchild may still own the output pipe even though the test runner itself exited.
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            expired = true;
            Append(output, "The test process exceeded its wall-clock limit. The gate fails this step without a retry.");
        }

        string text;
        lock (output)
        {
            text = output.ToString();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
        await File.WriteAllTextAsync(outputFile, command.OmitOutputFromLog ? "Inventory omitted.\n" : text, cancellationToken).ConfigureAwait(false);
        return new CommandResult(command.Display, expired ? 124 : process.ExitCode, Stopwatch.GetElapsedTime(started), outputFile, text);
    }

    private static void Append(StringBuilder output, string? line)
    {
        if (line is not null)
        {
            lock (output)
            {
                output.Append(line).Append('\n');
            }
        }
    }
}
