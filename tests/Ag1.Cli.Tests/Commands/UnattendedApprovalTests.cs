using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// A client with nobody at it (2026-12-11, the trial of session ses_01a2640f…): its output redirected and its role the owner's, as the dev
/// runner's headless owner is (<c>AG1S_DEV_HEADLESS_OWNER=1</c>). A plan put to the owner is never answered by it: it says that the plan
/// waits, for whom and how to answer it, and goes on following the turn, while <c>ag1s plan show|accept|reject</c> from another such terminal
/// answers it. An ordinary question it denies so that the run does not wait, and the model is told that nobody was there, not that a user
/// said no.
/// </summary>
public sealed class UnattendedApprovalTests
{
    private const string Write = """{"path":"summary.md","content":"# Summary\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_redirected_owner_leaves_a_plan_waiting_says_how_to_answer_it_and_the_owner_answers_it_from_another_terminal()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(
            ModelScript.Call(("c1", "submit_plan", """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""")),
            ModelScript.Call(("c2", "submit_plan", """{"op":"submit","title":"Build the store"}""")),
            ModelScript.Say("I will split it."),
            ModelScript.Call(("c3", "submit_plan", """{"op":"submit","title":"Build the store, split"}""")),
            ModelScript.Say("Working."),
            ModelScript.Say("Working."),
            ModelScript.Say("Working."),
            ModelScript.Say("Working.")), Ct);
        var runner = new ScriptedTerminal { IsInteractive = false };

        Task<int> run = HeadlessAsync(bench, runner, "run", "--workspace", root, "--goal", "Build the store", "--plan-first", "--transcript", transcript);

        // The supervisor, another terminal with nobody at it, reads the plan while it waits, rejects it with words, then accepts the next.
        (int shown, ScriptedTerminal read) = await HeadlessAsync(bench, "plan", "show", await SessionAsync(bench), "--wait", "60");
        string id = await SessionAsync(bench);
        string hex = Digest(read.Output);
        (int rejected, ScriptedTerminal answered) = await HeadlessAsync(bench, "plan", "reject", id, hex, "--reason", "Split the store step in two.");
        (int second, ScriptedTerminal again) = await HeadlessAsync(bench, "plan", "show", id, "--wait", "60");
        (int accepted, ScriptedTerminal took) = await HeadlessAsync(bench, "plan", "accept", id, Digest(again.Output));
        int exit = await run;

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (shown, rejected, second, accepted));
        Assert.True(exit == ExitCodes.Success, $"run exited {exit}: {runner.Output} | {string.Join(" | ", runner.Errors)}");
        Assert.Contains($"rejected the plan of {id}, with your words", answered.Output, StringComparison.Ordinal);
        Assert.Contains($"accepted the plan of {id}", took.Output, StringComparison.Ordinal);

        // The client that followed the turn answered neither plan: it said each waits, for whom, and every way to answer it.
        Assert.Equal(2, CountOf(runner.Output, "A plan waits for the owner's answer. Nobody is at this terminal, so it does not answer it"));
        Assert.Contains($"ag1s plan show {id}, then ag1s plan accept {id} {hex} or ag1s plan reject {id} {hex} --reason", runner.Output, StringComparison.Ordinal);
        Assert.Contains("Answer it in the desktop app, or from the owner's terminal", runner.Output, StringComparison.Ordinal);
        Assert.Contains("--plan-first --accept-plan-by-rule", runner.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("denied: submit_plan", runner.Output, StringComparison.Ordinal);

        // What the journal holds: the one rejection is the owner's, with their words, and the acceptance is the owner's, not the rule's.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal("the user said: Split the store step in two.", Assert.Single(events.OfType<PlanRejected>()).Reason);
        Assert.Null(Assert.Single(events.OfType<PlanAccepted>()).ByRule);
        // The one denial on record is the owner's own rejection, through 'ag1s plan reject'.
        Assert.Equal("UserDenied", Assert.Single(events.OfType<OpDenied>()).Reason);
    }

    [Fact]
    // Locked down, so that the write asks.
    public async Task A_redirected_owner_denies_an_ordinary_question_as_nobody_there_and_the_model_is_not_told_a_user_said_no()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Not written.")), Ct);
        var runner = new ScriptedTerminal { IsInteractive = false };

        int exit = await HeadlessAsync(bench, runner, "run", "--workspace", root, "--access", "locked-down", "--prompt", "Write it.", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.False(File.Exists(Path.Combine(root, "summary.md")));
        Assert.Contains("not run, nobody is at this terminal to approve it: write", runner.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("denied: write", runner.Output, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal("Unattended", Assert.Single(events.OfType<OpDenied>()).Reason);
        Assert.Single(events.OfType<ApprovalDenied>());
    }

    /// <summary>The one session of the bench, once the run has started its goal: read off the goal's start as the journal sends it, on no clock.</summary>
    private static async Task<string> SessionAsync(HostBench bench)
    {
        await using TestClient watcher = await bench.ConnectAsync();
        Task started = watcher.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static stored => string.Equals(stored.Type, EventTypes.GoalStarted, StringComparison.Ordinal));
        await watcher.SubscribeAsync(fromSeq: 1);
        await started.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string stream = watcher.EventsOf<JournalEventBody>(UiMethods.JournalEvent).First(static stored => string.Equals(stored.Type, EventTypes.GoalStarted, StringComparison.Ordinal)).Stream;
        return stream.Substring(stream.IndexOf("ses_", StringComparison.Ordinal), 36);
    }

    /// <summary>The first twelve digits of the digest 'ag1s plan show' wrote.</summary>
    private static string Digest(string shown)
    {
        int at = shown.IndexOf("digest ", StringComparison.Ordinal);
        Assert.True(at >= 0, "plan show wrote no digest: " + shown);
        return shown.Substring(at + 7, 12);
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> HeadlessAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = false };
        return (await HeadlessAsync(bench, terminal, args), terminal);
    }

    /// <summary>
    /// A client whose input and output are redirected and that asks for the owner's role, as the dev runner's does with
    /// <c>AG1S_DEV_HEADLESS_OWNER=1</c> on a dev data directory; the bench's Host gives every client the role it asks for.
    /// </summary>
    private static Task<int> HeadlessAsync(HostBench bench, ScriptedTerminal terminal, params string[] args) =>
        CliApp.RunAsync(new CliContext(terminal, new BenchConnector(bench.Options.PipeName), Offline: true, "9.9.9", TimeProvider.System, HeadlessOwner: true), args, Ct);
}
