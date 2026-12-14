using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost.Strength;

/// <summary>How one run of the tests in the copy ended: its exit code, whether its time ran out, how long it took and the end of its output.</summary>
/// <param name="ExitCode">The exit code; null when it was stopped.</param>
/// <param name="TimedOut">Whether it ran past its time and was stopped.</param>
/// <param name="Elapsed">How long it ran.</param>
/// <param name="Tail">The end of its output.</param>
internal sealed record TestRun(int? ExitCode, bool TimedOut, TimeSpan Elapsed, string Tail)
{
    /// <summary>How much of a run's output is kept: its end.</summary>
    public const int TailBytes = 16 * 1024;

    private static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(2);

    /// <summary>Whether the tests passed: exit 0 within the time.</summary>
    public bool Passed => ExitCode == 0 && !TimedOut;

    /// <summary>
    /// Runs <paramref name="commandLine"/> with <paramref name="application"/> in <paramref name="directory"/>, as a check runs a verifier's
    /// command: in the call's own job, with the preload's refusal file of a contained tool host, its output read and kept to its end. Stopped,
    /// with everything it started, after <paramref name="limit"/>.
    /// </summary>
    public static async Task<TestRun> RunAsync(ToolContext context, string application, string commandLine, string directory, TimeSpan limit, CancellationToken cancellationToken)
    {
        NodeRefusals? refusals = NodeRefusals.For(context.Config);
        long started = context.Time.GetTimestamp();
        var tail = new OutputTail(TailBytes);
        bool timedOut = false;
        int? exitCode = null;
        using (ChildCommand command = ChildCommand.Start(application, commandLine, directory, refusals?.Variables))
        {
            Task pump = PumpAsync(command.Output, tail);
            Task exit = command.WaitForExitAsync();
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                Task waited = Task.Delay(limit, context.Time, stop.Token);
                if (await Task.WhenAny(exit, waited).ConfigureAwait(false) != exit)
                {
                    timedOut = !cancellationToken.IsCancellationRequested;
                    command.Terminate();
                }

                await stop.CancelAsync().ConfigureAwait(false);
            }

            if (context.Config.Contained)
            {
                // Nothing a run started outlives it, nor keeps its output open.
                ChildCommand.TerminateRestOfJob();
            }

            await exit.ConfigureAwait(false);
            exitCode = timedOut || cancellationToken.IsCancellationRequested ? null : command.ExitCode();
            await DrainAsync(pump, command.Output, context.Time).ConfigureAwait(false);
        }

        refusals?.Take();
        cancellationToken.ThrowIfCancellationRequested();
        return new TestRun(exitCode, timedOut, context.Time.GetElapsedTime(started), tail.Text());
    }

    private static async Task PumpAsync(Stream output, OutputTail tail)
    {
        byte[] buffer = new byte[64 * 1024];
        int read;
        while ((read = await output.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            tail.Append(buffer.AsSpan(0, read));
        }
    }

    /// <summary>Reads the output to its end; a process that still holds it after a short while has its pipe closed under it.</summary>
    private static async Task DrainAsync(Task pump, Stream output, TimeProvider time)
    {
        try
        {
            await pump.WaitAsync(DrainTime, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await output.DisposeAsync().ConfigureAwait(false);
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (Exception closed) when (closed is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The read was ended by closing the pipe, as intended.
            }
        }
        catch (Exception broken) when (broken is IOException or ObjectDisposedException)
        {
            // A pipe that broke ends the output where it broke.
        }
    }
}
