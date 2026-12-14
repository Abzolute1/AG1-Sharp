using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Properties;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The break-it pass of 2026-12-11: a turn that writes a file and runs a command is broken at every point where the journal is written,
/// not at points picked by hand. Once the journal's disk dies at that append (the Host killed there, or a disk full at the storage seam),
/// once the turn is cancelled right after it. Each time the journal stays valid, the session takes a new turn and ends it, nothing is run
/// twice, and nothing is recorded as done that was not.
/// </summary>
public sealed class BreakItSweepTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";
    private const string Shell = """{"command":"npm test"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>How many appends the clean turn makes: the points of the sweep.</summary>
    internal static async Task<int> AppendsAsync()
    {
        int appends = 0;
        await using KernelBench bench = await BenchAsync();
        bench.WrapWriter = writer => new InterceptingWriter(writer, _ =>
        {
            appends++;
            return Task.CompletedTask;
        });
        SessionActor session = await bench.StartSessionAsync();
        Kernel.Turns.TurnResult result = await session.PromptAsync("Write the file and run the tests.", Ct);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(1, Runs(bench, "shell"));
        return appends;
    }

    [Fact]
    public async Task A_journal_disk_that_dies_at_any_append_leaves_a_valid_journal_and_a_session_that_goes_on_without_running_anything_twice()
    {
        int points = await AppendsAsync();
        Assert.InRange(points, 10, 400);
        var broken = new List<string>();
        int died = 0;
        for (int failAt = 1; failAt <= points; failAt++)
        {
            (string why, bool dead) = await DiesAtAsync(failAt);
            died += dead ? 1 : 0;
            if (why.Length > 0)
            {
                broken.Add($"append {failAt}: {why}");
            }
        }

        Assert.Empty(broken);

        // Every point of the sweep was reached: the disk died there.
        Assert.Equal(points, died);
    }

    [Fact]
    public async Task A_turn_cancelled_after_any_append_leaves_a_valid_journal_and_the_same_session_takes_the_next_turn()
    {
        int points = await AppendsAsync();
        var broken = new List<string>();
        int stopped = 0;
        for (int cancelAt = 1; cancelAt <= points; cancelAt++)
        {
            (string why, bool cut) = await CancelledAtAsync(cancelAt);
            stopped += cut ? 1 : 0;
            if (why.Length > 0)
            {
                broken.Add($"append {cancelAt}: {why}");
            }
        }

        Assert.Empty(broken);

        // A cancellation after the turn's last append comes too late to stop it; the others stop it before its end.
        Assert.True(stopped >= points / 2, $"{stopped} of {points} cancellations stopped the turn before its end");
    }

    private static async Task<(string Why, bool Died)> DiesAtAsync(int failAt)
    {
        await using KernelBench bench = await BenchAsync();
        var state = new CompactionCrashTests.FailingWriter.State(failAt);
        bench.WrapWriter = writer => new CompactionCrashTests.FailingWriter(writer, state, static _ => { });
        SessionActor session;
        try
        {
            session = await bench.StartSessionAsync();
        }
        catch (Exception died) when (died is not OperationCanceledException)
        {
            // The disk died before the session was started: there is nothing to go on with.
            return (string.Empty, true);
        }

        SessionId id = session.SessionId;
        try
        {
            await session.PromptAsync("Write the file and run the tests.", Ct);
        }
        catch (Exception died) when (died is not OperationCanceledException)
        {
            // The process is dead from the failed append on; recovery follows.
        }

        bool dead = state.Appends >= failAt;
        bench.WrapWriter = static writer => writer;
        await bench.CrashAndRestartAsync();
        if (bench.Journal.Verify() is { IsValid: false } broken)
        {
            return ("the journal does not verify after the crash: " + broken.Detail, dead);
        }

        return (await GoesOnAsync(bench, await bench.OpenSessionAsync(id)), dead);
    }

    private static async Task<(string Why, bool Stopped)> CancelledAtAsync(int cancelAt)
    {
        await using KernelBench bench = await BenchAsync();
        using var stop = new CancellationTokenSource();
        int appends = 0;
        bench.WrapWriter = writer => new InterceptingWriter(writer, async _ =>
        {
            if (++appends == cancelAt)
            {
                await stop.CancelAsync();
            }
        });
        SessionActor session = await bench.StartSessionAsync();
        bool cut;
        try
        {
            cut = (await session.PromptAsync("Write the file and run the tests.", stop.Token)).Outcome != TurnOutcome.EndTurn;
        }
        catch (OperationCanceledException)
        {
            // Stopped where it was.
            cut = true;
        }

        return (await GoesOnAsync(bench, session), cut);
    }

    /// <summary>What is wrong with the session after the break, or empty when nothing is.</summary>
    internal static async Task<string> GoesOnAsync(KernelBench bench, SessionActor session)
    {
        if ((await session.DescribeAsync()).State == SessionState.Suspended)
        {
            await session.ResumeAsync(Ct);
        }

        Kernel.Turns.TurnResult next = await session.PromptAsync("Go on.", Ct);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        if (next.Outcome != TurnOutcome.EndTurn)
        {
            return $"the next turn ended {next.Outcome}: {next.ErrorMessage}";
        }

        if (Runs(bench, "shell") > 1 || Runs(bench, "write") > 1)
        {
            return $"run twice: shell {Runs(bench, "shell")}, write {Runs(bench, "write")}";
        }

        // Nothing is recorded as done that was not: a settled command was sent, and its kept output is stored.
        int settled = events.OfType<OpSucceeded>().Count();
        if (settled > 0 && bench.Tools.Calls.Count == 0)
        {
            return "an operation is recorded as done and nothing was sent";
        }

        if (bench.Journal.Verify() is { IsValid: false } invalid)
        {
            return "the journal does not verify: " + invalid.Detail;
        }

        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
        return replayed.Count != events.OfType<ContextCompiled>().Count() ? "the requests cannot be put together again from the journal" : string.Empty;
    }

    private static int Runs(KernelBench bench, string tool) =>
        bench.Tools.Calls.Count(call => string.Equals(call.Tool, tool, StringComparison.Ordinal) && !KernelBench.IsPreview(call));

    /// <summary>A bench whose model writes the file, then runs the tests, then is done, whatever its history holds.</summary>
    internal static async Task<KernelBench> BenchAsync()
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = new ReactiveModel([.. Enumerable.Repeat<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>(Next, 40)]);
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, "# pass 3\n# fail 0\n", exitCode: 0));
        return bench;
    }

    private static IReadOnlyList<ModelEvent> Next(IReadOnlyList<ModelRequest> requests)
    {
        string[] called = [.. requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()).Select(static call => call.Name)];
        return !called.Contains("write", StringComparer.Ordinal) ? Call("write", Write)
            : !called.Contains("shell", StringComparer.Ordinal) ? Call("shell", Shell)
            : ModelScript.Say("Done.");
    }
}
