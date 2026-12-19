using System.Globalization;
using System.Security.Cryptography;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// One running command: its output is forwarded as it arrives, and it is stopped when it runs out of time, is
/// cancelled, or writes more than one call may (design spec P3.4 contract 8, §7.1 CO-4, CO-5). However it ends,
/// the receipt carries the size and digest of everything it wrote.
/// </summary>
internal sealed class ShellRun : IDisposable
{
    private static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(2);

    private readonly ChildCommand _command;
    private readonly ToolContext _context;
    private readonly string _shell;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly OutputTail _tail = new(ToolLimits.ShellTailBytes);
    private readonly CancellationTokenSource _overLimit = new();
    private readonly long _limitBytes;
    private readonly MemoryStream _head = new();
    private readonly int _headBytes;
    private readonly NodeRefusals? _refusals;
    private long _bytes;
    private IReadOnlyList<string> _running = [];

    /// <summary>A run of a command started with <paramref name="refusals"/>, whose file is read when the command has ended.</summary>
    public ShellRun(ChildCommand command, ToolContext context, string shell, NodeRefusals? refusals)
        : this(command, context, shell, ToolLimits.ShellOutputLimitBytes, headBytes: ToolLimits.ShellTailBytes)
    {
        _refusals = refusals;
    }

    /// <summary>
    /// A run that stops its command after <paramref name="limitBytes"/> of output, and keeps the first
    /// <paramref name="headBytes"/> of it as well as the end (plan revision 49, E3: <c>repo</c>).
    /// </summary>
    public ShellRun(ChildCommand command, ToolContext context, string shell, long limitBytes, int headBytes)
    {
        _command = command;
        _context = context;
        _shell = shell;
        _limitBytes = limitBytes;
        _headBytes = headBytes;
    }

    /// <summary>The first bytes of the output, as many as the run keeps.</summary>
    public byte[] Head => _head.ToArray();

    /// <summary>Waits for the command to end or stops it. <paramref name="stop"/> fires on cancellation and on the time limit.</summary>
    public async Task<ToolOutcome> CompleteAsync(CancellationToken stop)
    {
        Task pump = PumpAsync();
        Task exit = _command.WaitForExitAsync();
        ToolStatus status = ToolStatus.Succeeded;
        using (var either = CancellationTokenSource.CreateLinkedTokenSource(stop, _overLimit.Token))
        {
            Task stopped = Task.Delay(Timeout.InfiniteTimeSpan, _context.Time, either.Token);
            if (await Task.WhenAny(exit, stopped).ConfigureAwait(false) != exit)
            {
                status = _overLimit.IsCancellationRequested ? ToolStatus.OutputLimit
                    : _context.Cancelled.IsCancellationRequested ? ToolStatus.Cancelled
                    : ToolStatus.TimedOut;
                if (status == ToolStatus.TimedOut)
                {
                    _running = _command.RunningPrograms();
                }

                _command.Terminate();
            }
        }

        await FinishForegroundAsync(_command, exit, _context.Config.Contained).ConfigureAwait(false);
        await DrainAsync(pump).ConfigureAwait(false);

        // Exit can win while the last bytes are still in the pipe. Only a fully drained
        // command within budget may succeed. Preserve a prior timeout or cancellation.
        bool truncated = _bytes > _limitBytes;
        if (status == ToolStatus.Succeeded && truncated)
        {
            status = ToolStatus.OutputLimit;
        }

        return Outcome(status, truncated);
    }

    /// <summary>
    /// Finish a foreground call before draining its output. A helper may inherit the write handle.
    /// Closing the read end alone cannot reliably interrupt a pending read on an anonymous pipe.
    /// </summary>
    internal static async Task FinishForegroundAsync(ChildCommand command, Task exit, bool contained)
    {
        if (contained)
        {
            ChildCommand.TerminateRestOfJob();
        }

        await exit.ConfigureAwait(false);
        if (!contained)
        {
            // The root has exited. Terminate only its private call job, never the host's job
            // or independent background jobs. This also releases any inherited write handles.
            command.Terminate();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _hash.Dispose();
        _overLimit.Dispose();
        _head.Dispose();
    }

    private static ToolFailure Failure(ErrorCode code, string message) => new(code.Value, code.Class, message);

    /// <summary>The first bytes of the output as text, in the encoding they are in: UTF-16 or UTF-8 (2026-12-11).</summary>
    private static string HeadText(ReadOnlySpan<byte> head)
    {
        System.Text.Encoding encoding = OutputText.Of(head, out int preamble);
        return encoding.CodePage == System.Text.Encoding.UTF8.CodePage
            ? TextFile.DecodeUtf8ForDisplay(head)
            : encoding.GetString(head[preamble..(preamble + ((head.Length - preamble) & ~1))]);
    }

    /// <summary>
    /// The programs of the command that were still running when it was stopped (2026-12-10), each once with how many there were,
    /// in the order the job listed them; the console hosts Windows gives a command are left out. Empty when none could be named.
    /// </summary>
    internal static string StillRunning(IReadOnlyList<string> programs)
    {
        const int MostNamed = 8;
        var counted = programs
            .Where(static name => !string.Equals(name, "conhost.exe", StringComparison.OrdinalIgnoreCase))
            .GroupBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.Count() == 1 ? group.Key : string.Create(CultureInfo.InvariantCulture, $"{group.Key} ({group.Count()})"))
            .ToList();
        return counted.Count == 0 ? string.Empty
            : "; still running then: " + string.Join(", ", counted.Take(MostNamed)) + (counted.Count > MostNamed ? ", and more" : string.Empty);
    }

    private async Task PumpAsync()
    {
        byte[] buffer = new byte[ToolOutputChunk.MaxBytes];
        int read;
        while ((read = await _command.Output.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            _hash.AppendData(buffer, 0, read);
            _tail.Append(buffer.AsSpan(0, read));
            if (_head.Length < _headBytes)
            {
                await _head.WriteAsync(buffer.AsMemory(0, (int)Math.Min(read, _headBytes - _head.Length)), CancellationToken.None).ConfigureAwait(false);
            }

            // Keep exactly the allowed prefix even when a read straddles the limit.
            // Continue draining for the byte count and digest after requesting termination.
            int send = (int)Math.Clamp(_limitBytes - _bytes, 0, read);
            _bytes += read;
            if (send < read && !_overLimit.IsCancellationRequested)
            {
                await _overLimit.CancelAsync().ConfigureAwait(false);
            }

            if (send > 0)
            {
                await _context.Output.WriteAsync(ToolStreams.Output, buffer.AsMemory(0, send), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Read any bytes still buffered at exit, retaining the fallback for a pipe that fails to close.
    /// </summary>
    private async Task DrainAsync(Task pump)
    {
        try
        {
            await pump.WaitAsync(DrainTime, _context.Time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await _command.Output.DisposeAsync().ConfigureAwait(false);
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (Exception closed) when (closed is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The read was ended by closing the pipe, as intended.
            }
        }
    }

    private ToolOutcome Outcome(ToolStatus status, bool truncated)
    {
        Span<byte> digest = stackalloc byte[Sha256Digest.ByteLength];
        _hash.GetCurrentHash(digest);
        int? exitCode = status == ToolStatus.Succeeded ? _command.ExitCode() : null;
        ReadOnlySpan<byte> head = _head.GetBuffer().AsSpan(0, (int)_head.Length);
        string tail = _tail.Text(head);

        // A command that ran with the user's own rights met no sandbox, whatever it printed (2026-12-03). What the preload refused
        // is read from the command's own file, which its output need not show (2026-12-10). A long output is read at its start as
        // well as its end: a program the sandbox lacks is often named before thousands of lines that follow (2026-12-11).
        NodeRefusal refusal = _refusals?.Take() ?? NodeRefusal.None;
        string seen = _bytes > ToolLimits.ShellTailBytes && _head.Length > 0 ? HeadText(head) + "\n" + tail : tail;
        (string? note, string? blocked) = _context.Config.Tier == ContainmentTier.HostControl ? (null, null) : SandboxHints.Find(exitCode, seen, refusal);

        if (exitCode == 1 && _shell is ShellInvocation.PowerShell or ShellInvocation.Pwsh && note is null)
        {
            note = "Exit 1 is the PowerShell process status. A native command may have returned a different nonzero code. "
                + "To preserve its exact code, use shell cmd for a batch file or put exit $LASTEXITCODE immediately after the native command.";
        }

        // The names the command lacked, for the Kernel to look for where a run with full rights would (2026-12-11).
        string[]? missing = string.Equals(blocked, SandboxHints.Program, StringComparison.Ordinal) ? [.. SandboxHints.MissingPrograms(seen)] : null;
        var data = new ShellData(
            _shell,
            exitCode,
            TimedOut: status == ToolStatus.TimedOut,
            OutputLimit: truncated,
            _bytes,
            ExpectedDigest.Hex(new Sha256Digest(digest)),
            tail,
            note,
            blocked,
            missing);
        ToolFailure? error = status switch
        {
            ToolStatus.TimedOut => Failure(
                ErrorCodes.ToolTimedOut,
                $"The command ran longer than {_context.TimeoutMs} ms and was stopped{StillRunning(_running)}. A timeout does not identify its cause or show that a different access level would help."),
            ToolStatus.OutputLimit => Failure(ErrorCodes.ToolOutputLimit, $"The command exceeded its output limit of {_limitBytes} bytes."),
            ToolStatus.Cancelled => Failure(ErrorCodes.ToolCancelled, "The command was cancelled and stopped."),
            _ => null,
        };

        // A command in a tier that can write may have changed the workspace however it ended; one that cannot, cannot have.
        EffectCertainty effect = _context.Config.Tier >= ContainmentTier.Write ? EffectCertainty.Committed : EffectCertainty.None;
        return new ToolOutcome(status, effect, ToolJson.WriteData(data), error, Target: null, exitCode);
    }
}
