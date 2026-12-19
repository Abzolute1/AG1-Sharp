using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The tool calls of <c>conversation.read</c> and the event <c>turn.thinking</c> (plan revision 74, row D-P6-04;
/// design notes C17): each call says what it acted on and what became of it, linked to its operation
/// as the Kernel links them; a call the catalog refused says why; the model's reasoning streams to subscribers.
/// </summary>
public sealed class ConversationCallsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_full_access_command_that_exits_nonzero_is_visible_as_a_failed_command()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string script = HostBench.Script(ModelScript.Call(("c1", "shell", """{"command":"exit 7"}""")), ModelScript.Say("Failed."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, script, "full-access"));
        await owner.PromptAsync(session.SessionId, "Run the exit code check.");
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        ConversationCallBody call = Assert.Single(read.Turns[0].Answers[0].Calls!);
        Assert.Equal(CallOutcomes.Failed, call.Outcome);
        Assert.Contains("code 7", call.Detail, StringComparison.Ordinal);
        Assert.Contains("Full Access", call.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_call_says_what_it_acted_on_and_whether_it_ran_failed_or_was_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}"""), ("c2", "read", """{"path":"missing.txt"}"""), ("c3", "read", """{"lines":3}""")),
            ModelScript.Say("Read what there was.")));
        await owner.PromptAsync(session.SessionId, "Read the notes.");

        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));

        IReadOnlyList<ConversationCallBody> calls = read.Turns[0].Answers[0].Calls!;
        Assert.Equal(["c1", "c2", "c3"], calls.Select(static call => call.Id), StringComparer.Ordinal);
        Assert.Equal(("read", "notes.txt", CallOutcomes.Done, null), (calls[0].Name, calls[0].Summary, calls[0].Outcome, calls[0].Detail));
        Assert.Equal("""{"path":"notes.txt"}""", calls[0].Arguments);
        Assert.Equal(("missing.txt", CallOutcomes.Failed), (calls[1].Summary, calls[1].Outcome));
        Assert.Equal("'missing.txt' does not exist. (AG1-PTH-005)", calls[1].Detail);
        Assert.Equal(CallOutcomes.Refused, calls[2].Outcome);
        Assert.False(string.IsNullOrWhiteSpace(calls[2].Detail));
        Assert.Empty(read.Turns[0].Answers[1].Calls!);
    }

    [Fact]
    public async Task Known_state_writes_are_shown_as_done_even_though_the_raw_provider_calls_omitted_their_preconditions()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        string root = bench.NewDirectory();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("w1", "write", """{"path":"notes.txt","content":"hello\n"}""")),
            ModelScript.Call(("w2", "write", """{"path":"notes.txt","content":"again\n"}""")),
            ModelScript.Say("Written.")));

        await owner.PromptAsync(session.SessionId, "Write the notes.");

        ConversationTurnBody turn = Assert.Single((await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1))).Turns);
        IReadOnlyList<ConversationCallBody> shown = [.. turn.Answers.SelectMany(static answer => answer.Calls ?? [])];
        Assert.Equal([("w1", "write", CallOutcomes.Done), ("w2", "write", CallOutcomes.Done)], shown.Select(static call => (call.Id, call.Name, call.Outcome)));
        Assert.All(shown, static call =>
        {
            Assert.DoesNotContain("expectedSha256", call.Arguments, StringComparison.Ordinal);
            Assert.Null(call.Detail);
        });
        Assert.Equal("again\n", await File.ReadAllTextAsync(Path.Combine(root, "notes.txt"), Ct));
    }

    [Fact]
    public async Task The_models_reasoning_streams_to_a_subscriber_as_turn_thinking()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            [new ThinkingDelta("Weighing the options."), new TextDelta("Done."), new Usage(Input: 10, Output: 5), new Stop(StopReason.EndTurn)]));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();

        await owner.PromptAsync(session.SessionId, "Think first.");
        await watcher.WaitForBroadcastAsync<TurnTextBody>(UiMethods.TurnThinking, body => body.SessionId == session.SessionId && string.Equals(body.Text, "Weighing the options.", StringComparison.Ordinal));
        await watcher.WaitForBroadcastAsync<TurnTextBody>(UiMethods.TurnText, body => body.SessionId == session.SessionId && string.Equals(body.Text, "Done.", StringComparison.Ordinal));

        Assert.Single(watcher.EventsOf<TurnTextBody>(UiMethods.TurnThinking));
        Assert.Equal(["Done."], watcher.EventsOf<TurnTextBody>(UiMethods.TurnText).Select(static body => body.Text), StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_servers_timings_stream_as_turn_rate_and_each_answer_reads_back_its_latest()
    {
        // Plan revision 75, C18: the first answer's server reports timings, the second's does not.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            [new Timing(7_252, 18_530_290, 1, 0), new TextDelta("Hel"), new Timing(7_252, 18_530_290, 285, 6_336_020), new TextDelta("lo."), new Usage(Input: 7_256, Output: 285), new Stop(StopReason.EndTurn)],
            [new TextDelta("Again."), new Usage(Input: 10, Output: 2), new Stop(StopReason.EndTurn)]));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();

        // Make the lag deterministic. The issuing client can return while the reader is stalled.
        watcher.Stall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await owner.PromptAsync(session.SessionId, "Go.");
        Assert.Empty(watcher.EventsOf<TurnRateBody>(UiMethods.TurnRate));
        watcher.Stall.SetResult();
        await watcher.WaitForBroadcastAsync<TurnRateBody>(UiMethods.TurnRate, body => body.SessionId == session.SessionId && body.Generated == 285);
        await owner.PromptAsync(session.SessionId, "Again.");

        Assert.Equal(
            [(7_252, 18_530_290L, 1, 0L), (7_252, 18_530_290L, 285, 6_336_020L)],
            watcher.EventsOf<TurnRateBody>(UiMethods.TurnRate).Select(static body => (body.PromptTokens, body.PromptMicros, body.Generated, body.GeneratedMicros)));
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 2));
        Assert.Equal(new ConversationTimingBody(7_252, 18_530_290, 285, 6_336_020), read.Turns[0].Answers[0].Timing);
        Assert.Null(read.Turns[1].Answers[0].Timing);
    }

    [Fact]
    public async Task One_timing_given_at_the_requests_end_streams_as_turn_rate_though_the_turn_ends_right_after()
    {
        // Strata (2026-12-13): no counters while it streams, its one timings with the last chunk, and the turn ends with that request.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            [new TextDelta("Done."), new Usage(Input: 216, Output: 937), new Timing(120, 300_500, 937, 5_000_000), new Stop(StopReason.EndTurn)]));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();

        await owner.PromptAsync(session.SessionId, "Go.");
        await watcher.WaitForBroadcastAsync<TurnRateBody>(UiMethods.TurnRate, body => body.SessionId == session.SessionId && body.Generated == 937);

        Assert.Equal([(120, 300_500L, 937, 5_000_000L)], watcher.EventsOf<TurnRateBody>(UiMethods.TurnRate).Select(static body => (body.PromptTokens, body.PromptMicros, body.Generated, body.GeneratedMicros)));
    }

    [Theory]
    [InlineData("""{"path":"a.txt","content":"x"}""", "a.txt")]
    [InlineData("""{"command":"dir"}""", "dir")]
    [InlineData("""{"command":"type x.txt","path":"x.txt"}""", "x.txt")]
    [InlineData("""{"lines":3,"pattern":"NOTE"}""", "NOTE")]
    [InlineData("""{"mode":"fast","other":"x"}""", "fast")]
    [InlineData("""{"lines":3}""", "")]
    [InlineData("""["not","an","object"]""", "")]
    public void The_summary_is_the_argument_that_says_most(string arguments, string expected)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);
        Assert.Equal(expected, CallLinks.Summary(document.RootElement));
    }

    [Fact]
    public void A_long_summary_is_cut()
    {
        using JsonDocument document = JsonDocument.Parse("{\"path\":\"" + new string('a', ConversationLimits.MaxSummaryLength + 20) + "\"}");
        Assert.Equal(ConversationLimits.MaxSummaryLength, CallLinks.Summary(document.RootElement).Length);
    }
}
