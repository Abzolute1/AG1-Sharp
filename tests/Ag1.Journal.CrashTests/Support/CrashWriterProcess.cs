using System.Diagnostics;
using System.Globalization;

namespace Ag1.Journal.CrashTests.Support;

/// <summary>
/// Runs <c>Ag1.CrashWriter</c> as a child process and reads its acknowledgement lines. The writer prints an
/// <c>ACK</c> only after the journal acknowledged the batch, so every line read here is a durability promise.
/// </summary>
internal sealed class CrashWriterProcess : IDisposable
{
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(120);

    private readonly Process _process;
    private readonly CancellationTokenSource _guard;

    private CrashWriterProcess(Process process, CancellationTokenSource guard)
    {
        _process = process;
        _guard = guard;
    }

    /// <summary>The lines the writer printed that were not acknowledgements (session, lock probe).</summary>
    public List<string> OtherLines { get; } = [];

    /// <summary>Every acknowledgement read so far, in order.</summary>
    public List<Acknowledgement> Acknowledgements { get; } = [];

    public int ExitCode => _process.ExitCode;

    public static CrashWriterProcess Start(params string[] arguments)
    {
        string executable = Path.Combine(AppContext.BaseDirectory, "Ag1.CrashWriter.exe");
        var startInfo = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("The crash writer did not start.");
        var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(HangGuard);
        return new CrashWriterProcess(process, guard);
    }

    /// <summary>Reads lines until <paramref name="count"/> acknowledgements have been seen. Returns false if the output ended first.</summary>
    public async Task<bool> ReadAcknowledgementsAsync(int count)
    {
        while (Acknowledgements.Count < count)
        {
            if (!await ReadLineAsync())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads lines until one equals <paramref name="marker"/>. Returns false if the output ended first.</summary>
    public async Task<bool> ReadUntilAsync(string marker)
    {
        while (!OtherLines.Contains(marker, StringComparer.Ordinal))
        {
            if (!await ReadLineAsync())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Kills the process the way a crash does, then collects every line it had already written.</summary>
    public async Task KillAsync()
    {
        _process.Kill();
        await DrainAsync();
    }

    /// <summary>Reads to the end of the output and waits for the process to exit on its own.</summary>
    public async Task DrainAsync()
    {
        while (await ReadLineAsync())
        {
        }

        await _process.WaitForExitAsync(_guard.Token);
        // On Windows an exit code can be visible before the process handle is signaled.
        // Wait for teardown before the parent opens the killed writer's WAL files.
        while (!await Task.Run(() => _process.WaitForExit(100), _guard.Token))
        {
            _guard.Token.ThrowIfCancellationRequested();
        }
    }

    public async Task<string> ReadErrorAsync() => await _process.StandardError.ReadToEndAsync(_guard.Token);

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
        }

        _process.Dispose();
        _guard.Dispose();
    }

    private async Task<bool> ReadLineAsync()
    {
        string? line = await _process.StandardOutput.ReadLineAsync(_guard.Token);
        if (line is null)
        {
            return false;
        }

        string[] parts = line.Split(' ');
        if (parts is ["ACK", var seq, var iteration])
        {
            Acknowledgements.Add(new Acknowledgement(
                long.Parse(seq, CultureInfo.InvariantCulture),
                int.Parse(iteration, CultureInfo.InvariantCulture)));
        }
        else
        {
            OtherLines.Add(line);
        }

        return true;
    }
}
