using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Host.Events;
using Ag1.Host.Pipes;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>conversation.read</c> and <c>session.list</c>'s run state (plan revision 73, row D-P6-03;
/// design notes C13): a session's turns come back with the words the journal's blobs hold, paged
/// and bounded, to an automation connection as to an owner; the list says which sessions run, stall or wait for review.
/// </summary>
public sealed class ConversationReadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string TwoTurns => HostBench.Script(
        ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
        [new ThinkingDelta("The notes say hello."), new TextDelta("They say hello."), new Usage(Input: 120, Output: 30), new Stop(StopReason.EndTurn)],
        ModelScript.Say("Second answer."));

    [Fact]
    public async Task A_sessions_turns_come_back_with_their_prompts_answers_thinking_tools_tokens_and_outcomes()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, SessionInfoBody session) = await TwoTurnsAsync(bench);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        ConversationBody read = await automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, ConversationLimits.MaxTurns));

        Assert.False(read.More);
        Assert.Equal(["Read the notes.", "Again."], read.Turns.Select(static turn => turn.Prompt), StringComparer.Ordinal);
        ConversationTurnBody first = read.Turns[0];
        Assert.Equal(2, first.Answers.Count);
        Assert.Equal((1, "", "", StopReason.ToolUse, 100, 20), Shape(first.Answers[0]));
        Assert.Equal(["read"], first.Answers[0].Tools, StringComparer.Ordinal);
        Assert.Equal((2, "They say hello.", "The notes say hello.", StopReason.EndTurn, 120, 30), Shape(first.Answers[1]));
        Assert.Empty(first.Answers[1].Tools);
        Assert.Equal(TurnOutcome.EndTurn, first.Outcome);
        Assert.True(first.EndedSeq > first.Seq);
        Assert.False(first.PromptTruncated || first.Answers.Any(static answer => answer.TextTruncated || answer.ThinkingTruncated));
        Assert.All(first.Answers, static answer => Assert.InRange(answer.ElapsedMs, 0, 60_000));
        Assert.Equal("Second answer.", Assert.Single(read.Turns[1].Answers).Text);
        Assert.True(read.Turns[1].Seq > first.EndedSeq);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(events.OfType<TurnStarted>().Select(static started => started.TurnId), read.Turns.Select(static turn => turn.TurnId));
        await owner.DisposeAsync();
    }

    [Fact]
    public async Task Each_answers_elapsed_time_is_the_one_between_its_request_and_its_response_in_the_journal()
    {
        await using HostBench bench = await HostBench.StartAsync(time: new SteppingTime());
        (_, SessionInfoBody session) = await TwoTurnsAsync(bench);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        JournalReadResultBody journal = await automation.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(1, 1_024));

        ConversationBody read = await automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, ConversationLimits.MaxTurns));

        ConversationTurnBody first = read.Turns[0];
        foreach (ConversationAnswerBody answer in first.Answers)
        {
            DateTimeOffset asked = At(journal, EventTypes.TurnModelRequested, first.TurnId, answer.Request);
            DateTimeOffset answered = At(journal, EventTypes.TurnModelResponded, first.TurnId, answer.Request);
            Assert.True(answered > asked);
            Assert.Equal((long)(answered - asked).TotalMilliseconds, answer.ElapsedMs);
        }
    }

    [Fact]
    public void A_turn_too_large_to_send_whole_keeps_its_latest_answers_and_flags_the_earliest_as_cut()
    {
        string full = new('x', ConversationLimits.MaxTextLength);
        ConversationAnswerBody Answer(int request) => new(request, full, false, request == 1 ? "thought" : string.Empty, false, [], StopReason.ToolUse, 1, 1, 0);
        var turn = new ConversationTurnBody(Ag1.Domain.Ids.TurnId.Parse("trn_0000000000000000000000000000000a"), 1, "Go.", false, [.. Enumerable.Range(1, 40).Select(Answer)]);

        ConversationTurnBody fitted = ConversationReader.Fit(turn);

        Assert.True(ConversationReader.SizeOf(turn) > ConversationLimits.MaxBodyBytes);
        Assert.InRange(ConversationReader.SizeOf(fitted), 1, ConversationLimits.MaxBodyBytes);
        int cut = fitted.Answers.TakeWhile(static answer => answer.Text.Length == 0).Count();
        Assert.InRange(cut, 1, 39);
        Assert.All(fitted.Answers.Take(cut), static answer => Assert.True(answer.TextTruncated));
        Assert.True(fitted.Answers[0].ThinkingTruncated);
        Assert.False(fitted.Answers[1].ThinkingTruncated);
        Assert.All(fitted.Answers.Skip(cut), answer => Assert.Equal((full, false), (answer.Text, answer.TextTruncated)));
    }

    [Fact]
    public void A_page_takes_turns_from_the_newest_while_they_fit_and_says_when_it_left_one_out()
    {
        ConversationTurnBody Turn(int seq, int answers) => new(
            Ag1.Domain.Ids.TurnId.Parse($"trn_{seq:x32}"), seq, "Go.", false,
            [.. Enumerable.Range(1, answers).Select(request => new ConversationAnswerBody(request, new string('x', ConversationLimits.MaxTextLength), false, string.Empty, false, [], StopReason.ToolUse, 1, 1, 0))]);
        ConversationTurnBody small = Turn(1, 1);

        ConversationBody threeLarge = ConversationReader.Page([Turn(30, 14), Turn(20, 14), Turn(10, 14)], earlier: false);
        ConversationBody allFit = ConversationReader.Page([Turn(3, 1), small], earlier: false);
        ConversationBody earlier = ConversationReader.Page([small], earlier: true);
        ConversationBody oneHuge = ConversationReader.Page([Turn(5, 40)], earlier: false);

        Assert.Equal([20L, 30L], threeLarge.Turns.Select(static turn => turn.Seq));
        Assert.True(threeLarge.More);
        Assert.Equal([1L, 3L], allFit.Turns.Select(static turn => turn.Seq));
        Assert.False(allFit.More);
        Assert.True(earlier.More);
        ConversationTurnBody huge = Assert.Single(oneHuge.Turns);
        Assert.InRange(ConversationReader.SizeOf(huge), 1, ConversationLimits.MaxBodyBytes);
        Assert.True(huge.Answers[0].TextTruncated);
        Assert.False(oneHuge.More);
    }

    [Fact]
    public async Task Turns_are_paged_back_from_the_newest_and_more_says_whether_earlier_ones_exist()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session) = await TwoTurnsAsync(bench);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        ConversationBody newest = await automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        ConversationBody earlier = await automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1, newest.Turns[0].Seq));
        ConversationBody none = await automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 5, earlier.Turns[0].Seq));

        Assert.Equal(("Again.", true), (Assert.Single(newest.Turns).Prompt, newest.More));
        Assert.Equal(("Read the notes.", false), (Assert.Single(earlier.Turns).Prompt, earlier.More));
        Assert.Equal((0, false), (none.Turns.Count, none.More));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(ConversationLimits.MaxTurns + 1)]
    public async Task A_number_of_turns_outside_its_bounds_and_an_unknown_session_are_refused(int maxTurns)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session) = await TwoTurnsAsync(bench);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        HostCallException bounds = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, maxTurns)));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(Ag1.Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000000a"), 1)));

        Assert.Equal((ErrorCodes.TextMalformed.Value, ErrorCodes.EntityNotFound.Value), (bounds.Code, unknown.Code));
    }

    [Fact]
    public async Task A_session_runs_while_its_turn_is_open_and_is_idle_after_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        await owner.SetModeAsync("autonomous");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath started.txt -Value x; Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Stopped.")));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        string before = await RunAsync(automation, session);

        Task<TurnResultBody> turn = owner.PromptUntilAsync(session.SessionId, "Wait.", cancel.Token);
        await HostBench.FileCreatedAsync(root, "started.txt");
        string during = await RunAsync(automation, session);
        ConversationBody open = await automation.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        await cancel.CancelAsync();
        await turn;
        string after = await RunAsync(automation, session);

        Assert.Equal((SessionRunStates.Idle, SessionRunStates.Running, SessionRunStates.Idle), (before, during, after));
        ConversationTurnBody opened = Assert.Single(open.Turns);
        Assert.Equal(("Wait.", null, null), (opened.Prompt, opened.Outcome, opened.EndedSeq));
    }

    [Fact]
    public async Task A_session_whose_goal_stalled_is_listed_as_stalled()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(Ct))[0].WorkspaceId, HostBench.Script(Look(1), ModelScript.Say("One."), Look(2), ModelScript.Say("Two."), Look(3), ModelScript.Say("Three.")));
        // The harness carries the goal through its three turns by itself (plan revision 171); the third unchanged one stalls it.
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));

        Assert.Equal(SessionRunStates.Stalled, await RunAsync(owner, session));

        // Each turn ended while the goal had not ended, stalled or not (row D-P8-122): a cut at its request limit would be the goal's.
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, ConversationLimits.MaxTurns));
        Assert.Equal([true, true, true], read.Turns.Select(static turn => turn.UnderGoal));
    }

    [Fact]
    public async Task A_plain_turn_of_the_hosts_session_runs_past_fifty_model_requests_to_the_models_end_and_is_under_no_goal()
    {
        // Row D-P8-122: the Host gives a plain turn no cap on its model requests.
        const int Calls = 55;
        await using HostBench bench = await HostBench.StartAsync();
        string folder = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "hello\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        IReadOnlyList<Contracts.Model.ModelEvent>[] answers =
        [
            .. Enumerable.Range(1, Calls).Select(static number => ModelScript.Call((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"c{number}"), "read", """{"path":"notes.txt"}"""))),
            ModelScript.Say("Done reading."),
        ];
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(answers));

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Read the notes again and again.");

        Assert.Equal((TurnOutcome.EndTurn, Calls + 1, "Done reading."), (result.Outcome, result.Requests, result.FinalText));
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        Assert.Null(Assert.Single(read.Turns).UnderGoal);
    }

    /// <summary>A call that changes nothing, each its own, which makes its turn one that counts towards a stall (audit 2026-12-02 G10).</summary>
    private static IReadOnlyList<Contracts.Model.ModelEvent> Look(int number) => ModelScript.Call((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"l{number}"), "ls", string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{"path":"look{{number}}"}""")));

    [Theory]
    [InlineData(true, null, SessionRunStates.Running)]
    [InlineData(true, GoalPhase.Stalled, SessionRunStates.Running)]
    [InlineData(false, null, SessionRunStates.Idle)]
    [InlineData(false, GoalPhase.Executing, SessionRunStates.Idle)]
    [InlineData(false, GoalPhase.Stalled, SessionRunStates.Stalled)]
    [InlineData(false, GoalPhase.ReviewRequired, SessionRunStates.ReviewRequired)]
    public void The_run_state_is_running_with_an_open_turn_else_the_goals_stall_or_review_else_idle(bool open, GoalPhase? goal, string expected) =>
        Assert.Equal(expected, RequestRouter.RunState(open, goal));

    [Theory]
    [InlineData(false, true, false, SessionRunStates.Paused)]
    [InlineData(false, true, true, SessionRunStates.PausedAtLimit)]
    [InlineData(true, true, true, SessionRunStates.Running)]
    public void A_goal_the_owner_paused_and_one_paused_at_its_limit_have_their_own_run_states(bool open, bool paused, bool atLimit, string expected) =>
        Assert.Equal(expected, RequestRouter.RunState(open, open ? null : GoalPhase.Stalled, paused, atLimit));

    [Fact]
    public void A_text_past_the_bound_is_cut_there_and_never_between_the_halves_of_a_surrogate_pair()
    {
        string exact = new('a', ConversationLimits.MaxTextLength);
        string longer = exact + "b";
        string pairAcross = new string('a', ConversationLimits.MaxTextLength - 1) + "\U0001F600" + "c";

        Assert.Equal((exact, false), ConversationReader.Cap(exact));
        Assert.Equal((exact, true), ConversationReader.Cap(longer));
        (string text, bool cut) = ConversationReader.Cap(pairAcross);
        Assert.Equal((ConversationLimits.MaxTextLength - 1, true), (text.Length, cut));
        Assert.False(char.IsHighSurrogate(text[^1]));
    }

    private static DateTimeOffset At(JournalReadResultBody journal, string type, Ag1.Domain.Ids.TurnId turn, int request) =>
        journal.Events.Single(stored => string.Equals(stored.Type, type, StringComparison.Ordinal)
            && string.Equals(stored.Payload.GetProperty("turnId").GetString(), turn.ToString(), StringComparison.Ordinal)
            && stored.Payload.GetProperty("request").GetInt32() == request).OccurredUtc;

    private static (int Request, string Text, string Thinking, StopReason Stop, int Input, int Output) Shape(ConversationAnswerBody answer) =>
        (answer.Request, answer.Text, answer.Thinking, answer.Stop, answer.InputTokens, answer.OutputTokens);

    private static async Task<string> RunAsync(TestClient client, SessionInfoBody session) =>
        (await client.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions.Single(listed => listed.SessionId == session.SessionId).Run!;

    private static async Task<(TestClient Owner, SessionInfoBody Session)> TwoTurnsAsync(HostBench bench)
    {
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, TwoTurns);
        await owner.PromptAsync(session.SessionId, "Read the notes.");
        await owner.PromptAsync(session.SessionId, "Again.");
        return (owner, session);
    }

    /// <summary>The real clock, moved 7 ms further on each time it is read, so that no two journal times are equal.</summary>
    private sealed class SteppingTime : TimeProvider
    {
        private long _reads;

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + TimeSpan.FromMilliseconds(7 * Interlocked.Increment(ref _reads));
    }
}
