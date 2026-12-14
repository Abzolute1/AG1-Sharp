using Ag1.Contracts.Ipc;

namespace Ag1.Hosting;

/// <summary>
/// How a client reaches the Host (design spec ADR-03; audit 2026-12-02, P2 and P4), shared by <c>ag1s</c> and the desktop: the
/// pipe is opened only when it is served by the expected Host (<see cref="HostPipeIdentity"/>), and nothing is written to a pipe
/// that is not. When the Host is to be started and does not answer, the wait ends as soon as it says why it stopped, in
/// <see cref="HostEnvironment.StartErrorFileName"/>, and the reason is the exception's message.
/// </summary>
/// <param name="PipeName">The pipe's name.</param>
/// <param name="HostExecutable">The full path of the Host that must serve the pipe, and that is started when none does.</param>
/// <param name="DataDirectory">The Host's data directory, under which its log and start error are written.</param>
internal sealed record HostPipeClient(string PipeName, string HostExecutable, string DataDirectory)
{
    private const int ProbeMs = 250;
    private const int SliceMs = 500;

    /// <summary>How long a client waits for a Host it started.</summary>
    public static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(20);

    /// <summary>The folder of the Host's log.</summary>
    public string LogDirectory => HostEnvironment.LogDirectory(DataDirectory);

    /// <summary>
    /// A stream to the Host; null when none serves the pipe and <paramref name="start"/> is null. With <paramref name="start"/>,
    /// a Host that does not serve the pipe is started by it and waited for.
    /// </summary>
    /// <exception cref="HostIdentityException">The pipe is served by another account or another program; nothing was sent.</exception>
    /// <exception cref="HostStartException">The Host was to be started and did not come up; the message says why.</exception>
    public async Task<Stream?> ConnectAsync(Func<bool>? start, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        if (await TryConnectAsync(ProbeMs, cancellationToken).ConfigureAwait(false) is { } running)
        {
            return running;
        }

        if (start is null)
        {
            return null;
        }

        if (!File.Exists(HostExecutable))
        {
            throw new HostStartException($"The Host is not installed where this client expects it: {HostExecutable} does not exist.");
        }

        DateTimeOffset launched = time.GetUtcNow();
        if (!start())
        {
            throw new HostStartException($"Windows would not start {HostExecutable}.");
        }

        long began = time.GetTimestamp();
        while (time.GetElapsedTime(began) < StartupLimit)
        {
            if (await TryConnectAsync(SliceMs, cancellationToken).ConfigureAwait(false) is { } started)
            {
                return started;
            }

            if (StartError(launched) is { } said)
            {
                throw new HostStartException($"The Host stopped while it started: {said}");
            }
        }

        throw new HostStartException($"The Host did not answer within {StartupLimit.TotalSeconds:0} seconds. Its log is in {LogDirectory}.");
    }

    /// <summary>What a Host that failed to start wrote at or after <paramref name="since"/>; null when it wrote nothing then.</summary>
    public string? StartError(DateTimeOffset since)
    {
        string path = Path.Combine(LogDirectory, HostEnvironment.StartErrorFileName);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.LastWriteTimeUtc < since.UtcDateTime.AddSeconds(-2))
            {
                return null;
            }

            using var reader = new StreamReader(path);
            char[] buffer = new char[4_096];
            int read = reader.ReadBlock(buffer, 0, buffer.Length);
            string text = new string(buffer, 0, read).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<Stream?> TryConnectAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        var pipe = HostPipeIdentity.CreateClient(PipeName);
        string? refusal;
        try
        {
            await pipe.ConnectAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
            refusal = HostPipeIdentity.Refusal(pipe.SafePipeHandle, HostExecutable);
        }
        catch (Exception absent) when (absent is TimeoutException or IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch (UnauthorizedAccessException notOurs)
        {
            // Another account owns a pipe by this user's name, or one this user may not open: nothing is sent to it.
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new HostIdentityException("The Host's pipe is held by another Windows account or by a program this user may not open, so nothing was sent to it. Sign out the other account or end that program, then start the Host again.", notOurs);
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        if (refusal is null)
        {
            return pipe;
        }

        await pipe.DisposeAsync().ConfigureAwait(false);
        throw new HostIdentityException($"Refused to talk to the Host's pipe, so nothing was sent to it: {refusal} Another program may be posing as the Host; end it, then start the Host again.");
    }
}
