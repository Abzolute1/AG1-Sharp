using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>Exit and end of output can arrive in either order. The same byte limit applies in both orders.</summary>
public sealed class ShellDrainTests
{
    [Theory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public async Task Bytes_buffered_when_the_command_exits_count_toward_the_limit(int limit, bool exceeded)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var bench = new ToolBench();
        string name = $"Ag1Drain-{Path.GetRandomFileName()}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        var clock = new DrainClock();
        using var forwarded = new MemoryStream();
        using var output = new OutputStreams((chunk, _) =>
        {
            forwarded.Write(chunk.Data.Span);
            ready.Set();
            return new ValueTask(clock.Draining.Task.WaitAsync(TimeSpan.FromSeconds(20), ct));
        });
        var config = ToolHostConfig.For(bench.Files.Grant, ContainmentTier.ReadOnly, contained: false, bench.Configured);
        var context = new ToolContext(bench.Workspace, config, output, 30_000, 1024, clock, ct);

        // The first write is held in transit. The child may then write the final three bytes and exit.
        string program = bench.Configured.Single(static p => string.Equals(p.Shell, "powershell", StringComparison.Ordinal)).Path;
        string script = $"$gate = [Threading.EventWaitHandle]::OpenExisting('{name}'); "
            + "[Console]::Out.Write('abc'); [Console]::Out.Flush(); if (-not $gate.WaitOne(15000)) { exit 9 }; "
            + "[Console]::Out.Write('def'); [Console]::Out.Flush()";
        using var command = ChildCommand.Start(program, $"\"{program}\" -NoLogo -NoProfile -NonInteractive -Command \"{script}\"", bench.Files.Root);
        using var run = new ShellRun(command, context, "powershell", limit, headBytes: 3);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(30));
        ToolOutcome outcome = await run.CompleteAsync(stop.Token);

        Assert.True(clock.Draining.Task.IsCompletedSuccessfully);
        Assert.Equal(0, command.ExitCode());
        ShellData data = ToolJson.ReadData<ShellData>(outcome.Data)!;
        Assert.Equal(6, data.OutputBytes);
        Assert.Equal(ExpectedDigest.Hex(Sha256Digest.Compute("abcdef"u8)), data.OutputSha256);
        Assert.Equal("abc", Encoding.ASCII.GetString(run.Head));
        Assert.Equal("abcdef", data.Tail);
        Assert.Equal(exceeded ? ToolStatus.OutputLimit : ToolStatus.Succeeded, outcome.Status);
        Assert.Equal(exceeded, data.OutputLimit);
        Assert.Equal(exceeded ? null : (int?)0, outcome.ExitCode);
        Assert.Equal(outcome.ExitCode, data.ExitCode);
        Assert.Equal(exceeded ? ErrorCodes.ToolOutputLimit.Value : null, outcome.Error?.Code);
        if (exceeded)
        {
            Assert.Contains($"{limit} bytes", outcome.Error!.Message, StringComparison.Ordinal);
        }

        Assert.Equal("abcdef"[..limit], Encoding.ASCII.GetString(forwarded.ToArray()));
    }

    // ShellRun starts the drain timer only after it has observed process exit. Release the first
    // write at that point instead of depending on a sleep, process speed or the pipe's buffer size.
    private sealed class DrainClock : TimeProvider
    {
        public TaskCompletionSource Draining { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                Draining.TrySetResult();
            }

            return timer;
        }
    }
}
