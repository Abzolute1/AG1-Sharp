using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Strength;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>Exit and end of output can arrive in either order. The same byte limit applies in both orders.</summary>
public sealed class ShellDrainTests
{
    [Theory]
    [InlineData(6, ToolStatus.Succeeded)]
    [InlineData(5, ToolStatus.OutputLimit)]
    [InlineData(5, ToolStatus.Cancelled)]
    [InlineData(5, ToolStatus.TimedOut)]
    public async Task Buffered_bytes_count_toward_the_limit_without_overwriting_the_reason_a_run_stopped(int limit, ToolStatus expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var bench = new ToolBench();
        string name = $"Ag1Drain-{Path.GetRandomFileName()}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        bool interrupt = expected is ToolStatus.Cancelled or ToolStatus.TimedOut;
        using var written = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-written");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = new DrainClock();
        using var forwarded = new MemoryStream();
        using var output = new OutputStreams((chunk, _) =>
        {
            forwarded.Write(chunk.Data.Span);
            ready.Set();
            return new ValueTask(clock.Draining.Task.WaitAsync(TimeSpan.FromSeconds(20), ct));
        });
        var config = ToolHostConfig.For(bench.Files.Grant, ContainmentTier.ReadOnly, contained: false, bench.Configured);
        var context = new ToolContext(bench.Workspace, config, output, 30_000, 1024, clock, expected == ToolStatus.Cancelled ? stop.Token : ct);

        // The first write is held in transit. The last three bytes stay in the pipe until exit or interruption.
        string program = bench.Configured.Single(static p => string.Equals(p.Shell, "powershell", StringComparison.Ordinal)).Path;
        string script = $"$gate = [Threading.EventWaitHandle]::OpenExisting('{name}'); "
            + "[Console]::Out.Write('abc'); [Console]::Out.Flush(); if (-not $gate.WaitOne(15000)) { exit 9 }; "
            + "[Console]::Out.Write('def'); [Console]::Out.Flush()"
            + (interrupt ? $"; [void][Threading.EventWaitHandle]::OpenExisting('{name}-written').Set(); Start-Sleep -Seconds 30" : string.Empty);
        using var command = ChildCommand.Start(program, $"\"{program}\" -NoLogo -NoProfile -NonInteractive -Command \"{script}\"", bench.Files.Root);
        using var run = new ShellRun(command, context, "powershell", limit, headBytes: 3);
        stop.CancelAfter(TimeSpan.FromSeconds(30));
        Task<ToolOutcome> result = run.CompleteAsync(stop.Token);
        bool buffered = !interrupt || await Task.Run(() => written.WaitOne(TimeSpan.FromSeconds(15)), ct);
        if (interrupt)
        {
            await stop.CancelAsync();
        }

        ToolOutcome outcome = await result;
        Assert.True(buffered);
        Assert.True(clock.Draining.Task.IsCompletedSuccessfully);
        if (!interrupt)
        {
            Assert.Equal(0, command.ExitCode());
        }

        ShellData data = ToolJson.ReadData<ShellData>(outcome.Data)!;
        Assert.Equal(6, data.OutputBytes);
        Assert.Equal(ExpectedDigest.Hex(Sha256Digest.Compute("abcdef"u8)), data.OutputSha256);
        Assert.Equal("abc", Encoding.ASCII.GetString(run.Head));
        Assert.Equal("abcdef", data.Tail);
        Assert.Equal(expected, outcome.Status);
        Assert.Equal(expected == ToolStatus.TimedOut, data.TimedOut);
        Assert.Equal(limit < 6, data.OutputLimit);
        Assert.Equal(expected == ToolStatus.Succeeded ? (int?)0 : null, outcome.ExitCode);
        Assert.Equal(outcome.ExitCode, data.ExitCode);
        string? code = expected switch
        {
            ToolStatus.TimedOut => ErrorCodes.ToolTimedOut.Value,
            ToolStatus.Cancelled => ErrorCodes.ToolCancelled.Value,
            ToolStatus.OutputLimit => ErrorCodes.ToolOutputLimit.Value,
            _ => null,
        };
        Assert.Equal(code, outcome.Error?.Code);
        if (expected == ToolStatus.OutputLimit)
        {
            Assert.Contains($"{limit} bytes", outcome.Error!.Message, StringComparison.Ordinal);
        }

        Assert.Equal("abcdef"[..limit], Encoding.ASCII.GetString(forwarded.ToArray()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Finishing_a_command_stops_its_helper_but_spares_independent_background_jobs(bool strength)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var bench = new ToolBench();
        using var output = new OutputStreams(static (_, _) => ValueTask.CompletedTask);
        var config = ToolHostConfig.For(bench.Files.Grant, ContainmentTier.ReadOnly, contained: false, bench.Configured);
        var context = new ToolContext(bench.Workspace, config, output, 30_000, 1024, TimeProvider.System, ct);
        string program = bench.Configured.Single(static p => string.Equals(p.Shell, "powershell", StringComparison.Ordinal)).Path;

        // Both processes write to this call's pipe. The parent waits until the helper has written.
        // The helper gives up on its own even if cleanup breaks, so this test cannot hang.
        const string Script = "$start = [Diagnostics.ProcessStartInfo]::new(); "
            + "$start.FileName = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName; "
            + "$start.UseShellExecute = $false; $start.CreateNoWindow = $true; $start.RedirectStandardInput = $true; "
            + "$start.Arguments = '-NoLogo -NoProfile -NonInteractive -Command [Console]::WriteLine(123); "
            + "[IO.File]::WriteAllText(''ready'', ''ok''); Start-Sleep -Seconds 6; [IO.File]::WriteAllText(''late'', ''ok'')'; "
            + "$child = [Diagnostics.Process]::Start($start); "
            + "while (-not [IO.File]::Exists('ready') -and -not $child.HasExited) { Start-Sleep -Milliseconds 10 }; "
            + "[Console]::WriteLine('parent'); exit 7";
        string line = $"\"{program}\" -NoLogo -NoProfile -NonInteractive -Command \"{Script}\"";
        using var separate = ChildCommand.StartInOwnJob(program, $"\"{program}\" -NoLogo -NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 60\"", bench.Files.Root);
        string tail;
        if (strength)
        {
            TestRun result = await TestRun.RunAsync(context, program, line, bench.Files.Root, TimeSpan.FromSeconds(30), ct);
            Assert.False(result.TimedOut);
            Assert.Equal(7, result.ExitCode);
            tail = result.Tail;
        }
        else
        {
            using var command = ChildCommand.Start(program, line, bench.Files.Root);
            using var run = new ShellRun(command, context, "powershell", refusals: null);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(TimeSpan.FromSeconds(30));
            ToolOutcome outcome = await run.CompleteAsync(stop.Token);
            Assert.Equal(ToolStatus.Succeeded, outcome.Status);
            Assert.Equal(7, outcome.ExitCode);
            tail = ToolJson.ReadData<ShellData>(outcome.Data)!.Tail;
        }

        Assert.Contains("powershell.exe", separate.RunningPrograms(), StringComparer.OrdinalIgnoreCase);
        separate.Terminate();
        await separate.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal("123\r\nparent\r\n", tail);
        Assert.True(File.Exists(Path.Combine(bench.Files.Root, "ready")));
        Assert.False(File.Exists(Path.Combine(bench.Files.Root, "late")));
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
