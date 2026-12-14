using System.Security.Cryptography;
using Ag1.Security.Windows.Launching;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// One background job of the tool host (plan revision 51, J3): its process, in a job object of its own, the last
/// 64 KiB of its merged output with the total count, and its exit. A job still running after its lifetime is stopped.
/// </summary>
/// <remarks>
/// The whole output is kept too, up to <see cref="KeptBytes"/>, in a file of the container's temporary folder that is deleted when it
/// is closed (2026-12-11: only the last 64 KiB were kept, and a job's start, where a build names its first error, was lost). It is sent
/// once, with the first call that sees the exit, and the file is closed then. A longer output, or a folder the file cannot be made
/// in, leaves the last 64 KiB as before. While the job runs, its end is what can be read (<c>tail</c>, up to 64 KiB).
/// </remarks>
internal sealed class RunningJob : IDisposable
{
    /// <summary>How much of the end of the output is kept (contract 15).</summary>
    public const int RingBytes = 64 * 1024;

    /// <summary>How much of a job's output is kept whole: as much as one <c>shell</c> command may write.</summary>
    public const long KeptBytes = Ag1.Tools.ToolLimits.ShellOutputLimitBytes;

    private const int StopWaitMs = 10_000;

    private readonly ChildCommand _command;
    private readonly TimeProvider _time;
    private readonly ITimer _deadline;
    private readonly Lock _gate = new();
    private readonly byte[] _ring = new byte[RingBytes];
    private readonly Task _done;
    private long _total;
    private int? _exitCode;
    private int _stopping;
    private FileStream? _whole;

    public RunningJob(ChildCommand command, TimeProvider time, TimeSpan lifetime)
    {
        _command = command;
        _time = time;
        _whole = Open();
        _done = RunAsync();
        _deadline = time.CreateTimer(static state => ((RunningJob)state!).Stop(), this, lifetime, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The job's process id.</summary>
    public int ProcessId => _command.ProcessId;

    /// <summary>Whether the job has exited and its output has ended.</summary>
    public bool Exited => _done.IsCompleted;

    /// <summary>The exit code, once it has exited.</summary>
    public int? ExitCode
    {
        get
        {
            lock (_gate)
            {
                return _exitCode;
            }
        }
    }

    /// <summary>How many bytes of output the job has written in all.</summary>
    public long OutputBytes
    {
        get
        {
            lock (_gate)
            {
                return _total;
            }
        }
    }

    /// <summary>The last <paramref name="bytes"/> of the output, at most what the ring keeps.</summary>
    public byte[] Tail(int bytes)
    {
        lock (_gate)
        {
            int kept = (int)Math.Min(_total, RingBytes);
            int count = Math.Min(bytes, kept);
            byte[] tail = new byte[count];
            long start = _total - count;
            for (int index = 0; index < count; index++)
            {
                tail[index] = _ring[(start + index) % RingBytes];
            }

            return tail;
        }
    }

    /// <summary>
    /// Writes the whole output to <paramref name="write"/>, once, after the exit: false when it is not kept, because the output was longer
    /// than <see cref="KeptBytes"/>, it was sent already, or it could not be kept at all.
    /// </summary>
    public async Task<bool> SendWholeAsync(Func<ReadOnlyMemory<byte>, ValueTask> write)
    {
        if (!Exited || Interlocked.Exchange(ref _whole, null) is not { } whole)
        {
            return false;
        }

        await using (whole.ConfigureAwait(false))
        {
            await whole.FlushAsync().ConfigureAwait(false);
            whole.Position = 0;
            byte[] buffer = new byte[64 * 1024];
            int read;
            while ((read = await whole.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await write(buffer.AsMemory(0, read)).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>Whether the owner stopped it (C39), so that the next call waits for its end before it reports.</summary>
    public bool Stopping => Volatile.Read(ref _stopping) != 0;

    /// <summary>Ends the job and everything it started at once, without waiting (the owner's stop, C39).</summary>
    public void StopNow()
    {
        Volatile.Write(ref _stopping, 1);
        Stop();
    }

    /// <summary>Ends the job and everything it started, and waits a bounded while for its end to be seen.</summary>
    public async Task StopAsync()
    {
        Stop();
        await Task.WhenAny(_done, Task.Delay(TimeSpan.FromMilliseconds(StopWaitMs), _time)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _deadline.Dispose();

        // Closing the job's own job object ends what is left of it.
        _command.Dispose();
        _whole?.Dispose();
    }

    /// <summary>The file the whole output is kept in, deleted when it is closed; null when none can be made.</summary>
    private static FileStream? Open()
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "ag1s-j" + RandomNumberGenerator.GetHexString(16, lowercase: true) + ".out");
            return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Adds what was read to the whole, or stops keeping it once it is longer than <see cref="KeptBytes"/> or cannot be written.</summary>
    private async Task KeepAsync(ReadOnlyMemory<byte> read, long total)
    {
        if (Volatile.Read(ref _whole) is not { } whole)
        {
            return;
        }

        try
        {
            if (total <= KeptBytes)
            {
                await whole.WriteAsync(read).ConfigureAwait(false);
                return;
            }
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // A full disk keeps the end only, as before.
        }

        if (Interlocked.Exchange(ref _whole, null) is { } dropped)
        {
            await dropped.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void Stop() => _command.Terminate();

    private async Task RunAsync()
    {
        byte[] buffer = new byte[16 * 1024];
        int read;
        long total;
        while ((read = await _command.Output.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            lock (_gate)
            {
                for (int index = 0; index < read; index++)
                {
                    _ring[(_total + index) % RingBytes] = buffer[index];
                }

                _total += read;
                total = _total;
            }

            await KeepAsync(buffer.AsMemory(0, read), total).ConfigureAwait(false);
        }

        await _command.WaitForExitAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _exitCode = _command.ExitCode();
        }
    }
}
