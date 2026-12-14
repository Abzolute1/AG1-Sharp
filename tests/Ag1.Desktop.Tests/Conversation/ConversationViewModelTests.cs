using System.Collections.ObjectModel;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The conversation against a real Host (P6.4 contracts 2 and 3; plan revision 73, C13): a selected session shows the
/// Host's turns; a prompt the desktop sends ends with the journal's words on screen; Stop cancels the turn through the
/// Host; after a resync the view holds the journal's words, not the partial stream. Envelopes the tests build by hand
/// are labelled as test data.
/// </summary>
public sealed class ConversationViewModelTests
{
    /// <summary>The longest any one step may take; a step that hangs fails the test instead of the run.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The longest a whole test may take, its teardown included: a test that hangs is failed and reported, and the run
    /// goes on (a mutant that hung the teardown of the turn it left running showed the need).
    /// </summary>
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Selecting_a_session_shows_the_Hosts_turns_with_their_prompts_and_answers()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("First answer."), ModelScript.Say("Second answer.")));
        await owner.PromptAsync(session.SessionId, "First question.");
        await owner.PromptAsync(session.SessionId, "Second question.");
        await using ShellViewModel shell = await ShellAsync(bench);

        ConversationViewModel conversation = await SelectAsync(shell, session);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 2, TestContext.Current.CancellationToken);

        Assert.Equal(["First question.", "Second question."], conversation.Turns.Select(static turn => turn.Prompt), StringComparer.Ordinal);
        Assert.Equal(["First answer.", "Second answer."], conversation.Turns.Select(static turn => Assert.Single(turn.Answers).Text), StringComparer.Ordinal);
        Assert.All(conversation.Turns, static turn => Assert.Equal((TurnOutcome.EndTurn, false, ""), (turn.Outcome!.Value, turn.IsOpen, turn.OutcomeLine)));
        Assert.False(conversation.HasEarlier);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_prompt_sent_from_the_desktop_ends_with_the_journals_words_on_screen_and_nothing_streamed_left()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Hello from the model.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);

        await conversation.SendAsync("  Hello?  ").WaitAsync(Bound, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 1 && !view.Turns[0].IsOpen, TestContext.Current.CancellationToken);

        TurnItem turn = Assert.Single(conversation.Turns);
        Assert.Equal(("Hello?", "Hello from the model.", TurnOutcome.EndTurn), (turn.Prompt, Assert.Single(turn.Answers).Text, turn.Outcome!.Value));
        Assert.Equal((false, null, null), (conversation.IsSending, conversation.Notice, conversation.Transcript.Open));

        // One prompt and one answer: what streamed and what the Host recorded are the same block, with nothing left of the stream.
        Assert.Collection(
            conversation.Transcript.Blocks,
            static block => Assert.Equal("Hello?", Assert.IsType<PromptBlock>(block).Text),
            static block => Assert.Equal(("Hello from the model.", true), (Assert.IsType<AnswerBlock>(block).Document.ToString(), ((AnswerBlock)block).HasActions)));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Stop_cancels_the_turn_through_the_Host_and_the_list_shows_it_running_until_then()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, SessionInfoBody session, string root) = await SessionAsync(bench, HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath started.txt -Value x; Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Stopped.")));
        await owner.SetModeAsync("autonomous");
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);

        Task sent = conversation.SendAsync("Wait a long time.");
        await HostBench.FileCreatedAsync(root, "started.txt");
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count == 1 && string.Equals(view.Sessions[0].Run, SessionRunStates.Running, StringComparison.Ordinal), TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 1 && view.Turns[0].IsOpen, TestContext.Current.CancellationToken);
        Assert.Equal(("Wait a long time.", "Working…"), (conversation.Turns[0].Prompt, conversation.Turns[0].OutcomeLine));
        Assert.True(conversation.IsSending);
        await conversation.StopAsync();
        await sent.WaitAsync(Bound, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 1 && !view.Turns[0].IsOpen, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => string.Equals(view.Sessions[0].Run, SessionRunStates.Idle, StringComparison.Ordinal), TestContext.Current.CancellationToken);

        Assert.Equal((TurnOutcome.Cancelled, "Stopped."), (conversation.Turns[0].Outcome!.Value, conversation.Turns[0].OutcomeLine));
        Assert.False(conversation.IsSending);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_turn_another_client_runs_appears_when_it_ends()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("From the CLI.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 0, TestContext.Current.CancellationToken);
        await conversation.SendAsync("   ").WaitAsync(Bound, TestContext.Current.CancellationToken);
        Assert.Equal((false, null), (conversation.IsSending, conversation.Notice));

        await owner.PromptAsync(session.SessionId, "Asked elsewhere.");

        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 1 && !view.Turns[0].IsOpen, TestContext.Current.CancellationToken);
        Assert.Equal(("Asked elsewhere.", "From the CLI."), (conversation.Turns[0].Prompt, Assert.Single(conversation.Turns[0].Answers).Text));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task After_a_resync_the_view_holds_the_journals_words_and_drops_the_partial_stream()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("The whole answer.")));
        await owner.PromptAsync(session.SessionId, "Question.");
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 1, TestContext.Current.CancellationToken);

        // Test data: a partial stream of a turn still open, then the Host's resync, as a slow subscriber would see them.
        conversation.OnEvent(Event(UiMethods.TurnThinking, new TurnTextBody(session.SessionId, TurnId.Parse("trn_0000000000000000000000000000000c"), "Weighing it")));
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, TurnId.Parse("trn_0000000000000000000000000000000c"), "The who")));
        TurnViewModel partial = Assert.Single(conversation.Transcript.Turns, static turn => turn.Record is null);
        Assert.Equal(("Weighing it", "The who"), (partial.Blocks.OfType<ThinkingBlock>().Single().Text, partial.Blocks.OfType<AnswerBlock>().Single().Document.ToString()));
        conversation.OnEvent(Event(UiMethods.Resync, new ResyncBody(1)));
        await InlineUi.UntilAsync(conversation, static view => view.Transcript.Turns.All(static turn => turn.Record is not null), TestContext.Current.CancellationToken);

        Assert.Equal("The whole answer.", Assert.Single(Assert.Single(conversation.Turns).Answers).Text);
        Assert.Equal(["Question.", "The whole answer."], conversation.Transcript.Blocks.Select(static block => block switch
        {
            PromptBlock prompt => prompt.Text,
            AnswerBlock answer => answer.Document.ToString(),
            _ => block.GetType().Name,
        }), StringComparer.Ordinal);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_retry_withdraws_the_streamed_answer_and_the_next_attempt_streams_it_anew()
    {
        // Audit 2026-12-02, P13: the transcript lets go what the failed attempt streamed; the retry streams it anew.
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId open = TurnId.Parse("trn_0000000000000000000000000000000c");

        conversation.OnEvent(Event(UiMethods.TurnThinking, new TurnTextBody(session.SessionId, open, "Weighing it")));
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, open, "Half an ans")));
        conversation.OnEvent(Event(UiMethods.TurnRetry, new TurnRetryBody(session.SessionId, open, 2, 741)));
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, open, "A whole answer.")));
        await InlineUi.UntilAsync(conversation, static view => view.Transcript.Turns.Any(static turn => turn.Record is null), TestContext.Current.CancellationToken);
        TurnViewModel partial = Assert.Single(conversation.Transcript.Turns, static turn => turn.Record is null);

        Assert.Equal(["A whole answer."], partial.Blocks.OfType<AnswerBlock>().Select(static block => block.Document.ToString()), StringComparer.Ordinal);
        Assert.Empty(partial.Blocks.OfType<ThinkingBlock>());
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Earlier_turns_are_read_on_request_before_those_shown()
    {
        await using HostBench bench = await HostBench.StartAsync();
        int count = ConversationLimits.MaxTurns + 2;
        (TestClient owner, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script([.. Enumerable.Range(1, count).Select(static index => ModelScript.Say($"Answer {index}."))]));
        for (int index = 1; index <= count; index++)
        {
            await owner.PromptAsync(session.SessionId, $"Question {index}.");
        }

        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == ConversationLimits.MaxTurns, TestContext.Current.CancellationToken);
        Assert.True(conversation.HasEarlier);
        Assert.Equal("Question 3.", conversation.Turns[0].Prompt);

        await conversation.LoadEarlierAsync(TestContext.Current.CancellationToken).WaitAsync(Bound, TestContext.Current.CancellationToken);

        Assert.Equal(count, conversation.Turns.Count);
        Assert.Equal(["Question 1.", "Question 2.", "Question 3."], conversation.Turns.Take(3).Select(static turn => turn.Prompt), StringComparer.Ordinal);
        Assert.False(conversation.HasEarlier);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_read_the_Host_refuses_is_said_at_the_end_and_the_next_change_reads_again()
    {
        // D18: before, one refusal ended the reading for good. Test data: a session id the Host does not know, so it refuses every read.
        await using HostBench bench = await HostBench.StartAsync();
        Stream stream = (await new BenchConnector(bench.Options.PipeName).ConnectAsync(start: false, TestContext.Current.CancellationToken))!;
        await using HostConnection connection = await HostConnection.OpenAsync(stream, IpcProtocol.OwnerRole, "test-desktop", static _ => ValueTask.CompletedTask, TestContext.Current.CancellationToken);
        await using var conversation = new ConversationViewModel(connection, new InlineUi(), "ses_0000000000000000000000000000000e");

        await conversation.LoadAsync(TestContext.Current.CancellationToken).WaitAsync(Bound, TestContext.Current.CancellationToken);
        NoticeBlock notice = Assert.IsType<NoticeBlock>(Assert.Single(conversation.Transcript.Blocks));
        // In plain words with what to do, never the id or the code (2026-12-03).
        const string Gone = "This session is no longer there. Start a new session to keep going.";
        Assert.Equal(Gone, notice.Text);

        for (int round = 1; round <= 2; round++)
        {
            conversation.Transcript.Notice("Waiting for the next read.");
            conversation.OnEvent(Event(UiMethods.Resync, new ResyncBody(round)));
            await InlineUi.UntilAsync(notice, () => string.Equals(notice.Text, Gone, StringComparison.Ordinal), TestContext.Current.CancellationToken);
        }

        Assert.Same(notice, Assert.Single(conversation.Transcript.Blocks));
    }

    [Fact]
    public void A_merge_inserts_new_turns_in_order_replaces_an_open_turn_that_moved_on_and_keeps_the_rest()
    {
        // Test data: turns built by hand.
        TurnItem closed = Turn("trn_a", 10, ended: 20, answers: 1);
        TurnItem open = Turn("trn_b", 30, ended: null, answers: 0);
        ObservableCollection<TurnItem> shown = [closed, open];

        ConversationViewModel.Merge(shown, [Turn("trn_a", 10, ended: 20, answers: 1), Turn("trn_b", 30, ended: 40, answers: 1), Turn("trn_0", 5, ended: 8, answers: 1)]);

        Assert.Equal(["trn_0", "trn_a", "trn_b"], shown.Select(static turn => turn.TurnId), StringComparer.Ordinal);
        Assert.Same(closed, shown[1]);
        Assert.Equal(40, shown[2].EndedSeq);
    }

    [Fact]
    public void The_notice_names_a_denial_nobody_could_answer_or_an_error_and_nothing_else()
    {
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000a");

        Assert.Null(TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false)));
        Assert.Contains("needed approval", TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.EndTurn, 1, "", BlockedOnApproval: true)), StringComparison.Ordinal);
        Assert.StartsWith("The model server could not be reached.", TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 1, "", BlockedOnApproval: false, "AG1-PRV-014")), StringComparison.Ordinal);

        // A failed turn says why in words, then its code (2026-12-13): a code without a sentence of its own says what to do.
        Assert.EndsWith(" (AG1-PRV-014)", TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 1, "", BlockedOnApproval: false, "AG1-PRV-014")), StringComparison.Ordinal);
        Assert.Equal(TurnNotices.EndedEarly + " (AG1-PRV-001)", TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 1, "", BlockedOnApproval: false, ErrorCode: "AG1-PRV-001")));
        Assert.Equal("No model is ready for this session. Choose one under the message box, or set one up in Settings. (AG1-PRV-006)", TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 1, "", BlockedOnApproval: false, ErrorCode: "AG1-PRV-006")));
    }

    /// <summary>
    /// The owner's turn of 2026-12-13 ended with only "The turn failed.": the background service's words of a failure now reach the notice,
    /// ids and codes taken out of them, with the code once at the end; a fault of AG1 Sharp itself is never said to have changed nothing.
    /// </summary>
    [Fact]
    public void A_failed_turn_s_notice_carries_the_service_s_words_and_its_code()
    {
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000a");

        string defect = TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 10, "", BlockedOnApproval: false, "AG1-GEN-001", "A fault in AG1 Sharp itself stopped this turn (InvalidOperationException: Sequence contains no elements). Nothing more was sent to the model; the session takes your next message."))!;
        Assert.Equal("A fault in AG1 Sharp itself stopped this turn (InvalidOperationException: Sequence contains no elements). Nothing more was sent to the model; the session takes your next message. If it keeps happening, restart AG1 Sharp. (AG1-GEN-001)", defect);
        Assert.Equal(TurnNotices.Fault + " (AG1-GEN-001)", TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 1, "", BlockedOnApproval: false, "AG1-GEN-001")));

        string tool = TurnNotices.Of(new TurnResultBody(turn, TurnOutcome.Failed, 3, "", BlockedOnApproval: false, "AG1-JRN-017", "Turn trn_0000000000000000000000000000000a cannot record this change: an artifact is recorded once (AG1-JRN-017)."))!;
        Assert.Equal("The reply stopped early. Turn cannot record this change: an artifact is recorded once. Send again; if it keeps happening, restart AG1 Sharp. (AG1-JRN-017)", tool);
    }

    [Fact]
    public async Task Live_tool_calls_show_running_then_done_or_failed_and_a_new_turn_starts_afresh()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId first = TurnId.Parse("trn_0000000000000000000000000000000a");
        TurnId second = TurnId.Parse("trn_0000000000000000000000000000000b");

        // Test data: tool events for the session, and one for another session that must be ignored.
        // While a call only runs, its group has nothing done to say and draws no row: the one live line says what runs (D-P8-65).
        // Each tool event also starts a reread, whose pass may come first (2026-12-11): each change is awaited until it is on screen.
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "read", "started", "notes.txt")));
        await SeenAsync(() => string.Equals(StatusOf(conversation, first), "Reading notes.txt", StringComparison.Ordinal));
        Assert.Equal((0, 1, "Reading notes.txt"), (Turn(conversation, first).Blocks.OfType<WorkBlock>().Count(), Statuses(conversation, first), Status(conversation, first)));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "shell", "started", "dir")));
        await SeenAsync(() => Shown(conversation, first)?.Live.Entries.Sum(static entry => entry.Calls.Count) == 2);
        Assert.Equal(1, Statuses(conversation, first));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "read", "done")));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "shell", "failed")));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(SessionId.Parse("ses_0000000000000000000000000000000f"), first, "write", "started", "x")));
        await SeenAsync(() => RowsOf(conversation, first).Count == 2);

        // One group of two rows, changed in place: the read kept its path when it ended, and the shell's failure is said in a word. A
        // common command is said by what it does (the session view of 2026-12-03, CommandWords): dir lists files.
        Assert.Equal([("Read notes.txt", ""), ("Listed files", "Failed")], Rows(conversation, first).Select(static row => (row.Text, row.State)));
        Assert.Equal(["Read notes.txt", "Listed files. Failed"], Rows(conversation, first).Select(static row => row.AutomationName), StringComparer.Ordinal);

        // Nothing runs and nothing came from the model since: once the last words were on screen long enough, the line says "Working".
        Turn(conversation, first).Blocks.OfType<StatusBlock>().Single().Tick(TimeProvider.System.GetUtcNow().AddSeconds(1));
        Assert.Equal("Working", Status(conversation, first));

        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, second, "Next")));
        await SeenAsync(() => Shown(conversation, second) is not null);
        TurnViewModel next = conversation.Transcript.Turns.Single(turn => string.Equals(turn.TurnId, TypedId.Format(second), StringComparison.Ordinal));
        Assert.Equal("Next", next.Blocks.OfType<AnswerBlock>().Single().Document.ToString());
        Assert.Empty(next.Blocks.OfType<WorkBlock>());
    }

    [Fact]
    public async Task The_live_rate_is_the_servers_latest_decode_rate_for_the_open_turn_and_a_new_turn_starts_afresh()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId first = TurnId.Parse("trn_0000000000000000000000000000000a");
        TurnId second = TurnId.Parse("trn_0000000000000000000000000000000b");

        // Test data (C18): the server's figures as they stream, and one for another session that must be ignored.
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, first, 7_252, 18_530_290, 1, 0)));
        Assert.Equal(string.Empty, Turn(conversation, first).LiveRate);
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, first, "Hel")));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, first, 7_252, 18_530_290, 285, 6_336_020)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(SessionId.Parse("ses_0000000000000000000000000000000f"), first, 1, 1, 1, 1)));

        Assert.Equal((RateText.PerSecond(285, 6_336_020), "Hel"), (Turn(conversation, first).LiveRate, Turn(conversation, first).Blocks.OfType<AnswerBlock>().Single().Document.ToString()));

        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, second, "Next")));
        Assert.Equal(string.Empty, Turn(conversation, second).LiveRate);
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, second, 0, 0, 10, 250_000)));
        Assert.Equal((RateText.PerSecond(10, 250_000), "Next"), (Turn(conversation, second).LiveRate, Turn(conversation, second).Blocks.OfType<AnswerBlock>().Single().Document.ToString()));
    }

    [Fact]
    public async Task The_live_decode_speed_is_the_sessions_own_and_goes_while_a_prompt_is_read_a_tool_runs_or_the_request_is_sent_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000a");
        SessionId other = SessionId.Parse("ses_0000000000000000000000000000000f");

        // Test data (D-P8-114): llama.cpp's counters as turn.rate carries them, 40 tokens over a second of decode time; another session's ignored.
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, turn, "Hel")));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 7_252, 18_530_290, 1, 0)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(other, turn, 1, 1, 1_000, 1_000)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 7_252, 18_530_290, 41, 1_000_000)));
        Assert.Equal(string.Empty, conversation.Speed.Text);
        conversation.Speed.Tick();
        Assert.Equal((true, string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{40.0:0.0} tok/s")), (conversation.Speed.IsActive, conversation.Speed.Text));

        // The next request is read: no figure while the prompt is read.
        conversation.OnEvent(Event(UiMethods.TurnActivity, new TurnActivityBody(session.SessionId, turn, TurnActivityStates.Reading, Processed: 10, Total: 100)));
        Assert.Equal((false, string.Empty), (conversation.Speed.IsActive, conversation.Speed.Text));

        // A tool starts, and a retry: each ends the figure at once.
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 0, 0, 1, 0)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 0, 0, 41, 1_000_000)));
        Assert.True(conversation.Speed.IsActive);
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, turn, "read", "started", "a.txt")));
        await SeenAsync(() => !conversation.Speed.IsActive);
        Assert.False(conversation.Speed.IsActive);
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 0, 0, 1, 0)));
        conversation.OnEvent(Event(UiMethods.TurnRetry, new TurnRetryBody(session.SessionId, turn, 2, 0)));
        await SeenAsync(() => Shown(conversation, turn)?.Retrying == true);
        Assert.False(conversation.Speed.IsActive);
    }

    [Fact]
    public async Task A_live_web_call_keeps_its_query_and_gains_its_sources_when_it_is_done()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000a");
        string pixels = Convert.ToBase64String(new byte[SourceItem.IconSize * SourceItem.IconSize * 4]);

        // Test data (C21): the Host's events for a web call, as the Kernel announces it.
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, turn, "web_search", "started", "rust ownership")));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, turn, "web_search", "done", Sources: [new Ag1.Contracts.Tools.WebPageSource("https://doc.rust-lang.org/book", "The Book", "doc.rust-lang.org", pixels), new Ag1.Contracts.Tools.WebPageSource("https://e.example/", "E", "e.example")])));

        await SeenAsync(() => RowsOf(conversation, turn).Any(static row => row.Sources.Count > 0));
        WorkRow call = Assert.Single(Rows(conversation, turn));
        Assert.Equal(("Searched the web for “rust ownership”", 2), (call.AutomationName, call.Sources.Count));
        Assert.Equal([true, false], call.Sources.Select(static source => source.HasIcon));
    }

    private static TurnItem Turn(string id, long seq, long? ended, int answers) =>
        new(id, seq, "Q", false, [.. Enumerable.Range(1, answers).Select(request => new AnswerItem(id, request, "A", false, string.Empty, false, [], 1, 1))], ended is null ? null : TurnOutcome.EndTurn, ended);

    /// <summary>Completes once <paramref name="holds"/> is true, checked under the UI lock after every post (InlineUi.UntilAsync).</summary>
    private static Task SeenAsync(Func<bool> holds) => InlineUi.UntilAsync(holds, TestContext.Current.CancellationToken);

    private static TurnViewModel? Shown(ConversationViewModel conversation, TurnId turn) =>
        conversation.Transcript.Turns.FirstOrDefault(shown => string.Equals(shown.TurnId, TypedId.Format(turn), StringComparison.Ordinal));

    private static string? StatusOf(ConversationViewModel conversation, TurnId turn) =>
        Shown(conversation, turn)?.Blocks.OfType<StatusBlock>().FirstOrDefault()?.AutomationName;

    private static IReadOnlyList<WorkRow> RowsOf(ConversationViewModel conversation, TurnId turn) =>
        [.. Shown(conversation, turn)?.Blocks.OfType<WorkBlock>().FirstOrDefault()?.Rows ?? []];

    private static Envelope Event(string method, object body) => new(EnvelopeKind.Event, 0, method, IpcBody.Encode(body));

    private static TurnViewModel Turn(ConversationViewModel conversation, TurnId turn) =>
        conversation.Transcript.Turns.Single(shown => string.Equals(shown.TurnId, TypedId.Format(turn), StringComparison.Ordinal));

    private static IReadOnlyList<WorkRow> Rows(ConversationViewModel conversation, TurnId turn) =>
        [.. Turn(conversation, turn).Blocks.OfType<WorkBlock>().Single().Rows];

    private static string Status(ConversationViewModel conversation, TurnId turn) =>
        Turn(conversation, turn).Blocks.OfType<StatusBlock>().Single().AutomationName;

    private static int Statuses(ConversationViewModel conversation, TurnId turn) =>
        Turn(conversation, turn).Blocks.OfType<StatusBlock>().Count();

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_message_sent_with_Plan_chosen_starts_a_plan_first_goal_whose_objective_it_is()
    {
        // C33: Plan under the input sends the next message as goal.start{mode: planFirst}; the Host's goal says so.
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("I will look first.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);

        await conversation.SendAsync("Tidy the notes", planFirst: true);
        await InlineUi.UntilAsync(conversation, static view => !view.IsSending, TestContext.Current.CancellationToken);
        TaskBody task = await owner.CallAsync<TaskReadBody, TaskBody>(UiMethods.TaskRead, new TaskReadBody(session.SessionId));

        Assert.Equal("Tidy the notes", task.Goal?.Objective);
        Assert.NotEqual("executing", task.Goal?.Phase, StringComparer.Ordinal);
    }

    /// <summary>
    /// Selects the session and waits for its conversation's first read (2026-12-11). That read, merged with no open turn, replaces the
    /// turns and takes the live figures away, so events a test fed before it came back were lost on a loaded machine: the decode speed
    /// read (False, "") and a live tool call's turn had no rows. The test's events now come after it, as a live turn's do.
    /// </summary>
    private static async Task<ConversationViewModel> SelectAsync(ShellViewModel shell, SessionInfoBody session)
    {
        string id = TypedId.Format(session.SessionId);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, id, StringComparison.Ordinal));
        ConversationViewModel conversation = shell.Conversation!;
        await InlineUi.UntilAsync(conversation, static view => view.IsRead, TestContext.Current.CancellationToken);
        return conversation;
    }

    private static async Task<ShellViewModel> ShellAsync(HostBench bench)
    {
        var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken).WaitAsync(Bound, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        return shell;
    }

    private static async Task<(TestClient Owner, SessionInfoBody Session, string Root)> SessionAsync(HostBench bench, string transcript)
    {
        string root = bench.NewDirectory();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        return (owner, await owner.CreateSessionAsync(workspace.WorkspaceId, transcript), root);
    }
}
