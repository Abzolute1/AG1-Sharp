using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// How the session view sends, queues and stops turns (Session-v11; the Host's turns of P7 belong to their session) against a scripted
/// Host. Stop targets an outgoing request by id or a turn found running by session. Closing the view leaves both alone.
/// </summary>
public sealed class TurnControlTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000a");

    [Fact]
    public async Task A_follow_up_written_while_a_turn_runs_is_queued_and_sent_when_it_ends()
    {
        var turnEnds = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new ConversationBody([], More: false);
        int sends = 0;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Volatile.Read(ref read)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => Interlocked.Increment(ref sends) == 1 ? turnEnds.Task : Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));

        Task sent = conversation.SendAsync("Sort the notes.");
        await host.UntilAsync(UiMethods.PromptSend, 1);
        Assert.True(ui.Read(() => conversation.IsRunning));

        await conversation.SendAsync("  Then run the tests.  ");
        Assert.Equal(["Then run the tests."], ui.Read(() => conversation.Queue.Items.Select(static item => item.Text).ToList()));
        Assert.Equal(1, host.Count(UiMethods.PromptSend));

        // The turn ends: the Host's words of it are closed, and the queued follow-up goes at once.
        Volatile.Write(ref read, new ConversationBody([Turn(open: false)], More: false));
        turnEnds.SetResult(Ended());
        await sent;
        await host.UntilAsync(UiMethods.PromptSend, 2);
        Assert.Equal(["Sort the notes.", "Then run the tests."], host.Bodies<PromptSendBody>(UiMethods.PromptSend).Select(static body => body.Prompt), StringComparer.Ordinal);
        Assert.Empty(ui.Read(() => conversation.Queue.Items));
    }

    [Fact]
    public async Task A_queued_follow_up_can_be_taken_back_before_it_is_sent()
    {
        var queue = new FollowUps();
        queue.Add("One", planFirst: false);
        queue.Add("   ", planFirst: false);
        queue.Add("Two", planFirst: true);

        queue.Remove(queue.Items[0]);

        Assert.Equal(new QueuedPrompt("Two", true), Assert.Single(queue.Items));
        Assert.Equal(new QueuedPrompt("Two", true), queue.TakeNext());
        Assert.Null(queue.TakeNext());
    }

    [Fact]
    public async Task A_turn_found_running_when_the_session_opens_is_followed_and_stopped_through_turn_stop()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: true)], More: false))
            .Answer(UiMethods.TurnStop, new TurnStopResultBody(Stopped: true)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));

        await conversation.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal((true, false), ui.Read(() => (conversation.IsRunning, conversation.IsSending)));

        await conversation.StopAsync();

        Assert.Equal(Session, Assert.Single(host.Bodies<SessionRefBody>(UiMethods.TurnStop)).SessionId);
        Assert.Equal(0, host.Count(UiMethods.PromptSend));
    }

    [Fact]
    public async Task Closing_the_sessions_view_leaves_its_turn_running_on_the_Host()
    {
        var turnEnds = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: true)], More: false))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => turnEnds.Task));
        Task sent;
        await using (var conversation = new ConversationViewModel(host.Connection, new InlineUi(), TypedId.Format(Session)))
        {
            sent = conversation.SendAsync("Sort the notes.");
            await host.UntilAsync(UiMethods.PromptSend, 1);
        }

        // Nothing was cancelled and nothing was stopped: the turn is the session's, not the window's.
        Assert.Equal((0, 0), (host.Count(ScriptedConnection.Cancelled), host.Count(UiMethods.TurnStop)));
        turnEnds.SetResult(Ended());
        await sent;
    }

    [Fact]
    public async Task A_stop_the_Host_refuses_is_said_under_the_composer()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: true)], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(TestContext.Current.CancellationToken);

        await conversation.StopAsync();

        Assert.Equal("The reply was not stopped. No answer to turn.stop.", ui.Read(() => conversation.Notice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stop_during_admission_cancels_only_the_original_request_and_preserves_unaccepted_text(bool plan)
    {
        var waiting = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], More: false))
            .Answer<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, _ => waiting.Task)
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, body => string.Equals(body.Prompt, "Next.", StringComparison.Ordinal) ? Task.FromResult(Ended()) : waiting.Task));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        Task<bool> sent = conversation.SendAsync("Read the notes.", planFirst: plan);
        await host.UntilAsync(plan ? UiMethods.GoalStart : UiMethods.PromptSend, 1);
        await conversation.StopAsync();
        await conversation.StopAsync();
        await host.UntilAsync(ScriptedConnection.Cancelled, 1);
        waiting.SetException(new HostCallException(Ag1.Domain.Errors.ErrorCodes.ToolCancelled.Value, "The request was cancelled."));

        Assert.False(await sent.WaitAsync(TestContext.Current.CancellationToken));
        await InlineUi.UntilAsync(conversation, static view => !view.IsRunning, TestContext.Current.CancellationToken);
        Assert.Equal("Stopped.", ui.Read(() => conversation.Notice));
        Assert.Equal((1, 0), (host.Count(ScriptedConnection.Cancelled), host.Count(UiMethods.TurnStop)));
        Assert.True(await conversation.SendAsync("Next."));
        Assert.Equal("Next.", host.Bodies<PromptSendBody>(UiMethods.PromptSend)[^1].Prompt);
    }

    [Fact]
    public async Task A_turn_read_before_its_reply_cannot_leave_Stop_on_screen_when_the_UI_catches_up()
    {
        var waiting = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: false)], More: false))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => waiting.Task));
        var ui = new HeldDispatcher();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        Task<bool> send = conversation.SendAsync("Sort the notes.");
        await host.UntilAsync(UiMethods.PromptSend, 1);
        ui.Draw();
        Assert.True(conversation.IsSending);

        // The event read and the final refresh arrive in a single UI pass, on opposite sides of the reply.
        await conversation.LoadAsync(TestContext.Current.CancellationToken);
        waiting.SetResult(Ended());
        Assert.True(await send);
        await conversation.LoadAsync(TestContext.Current.CancellationToken);
        ui.Draw();

        Assert.False(Assert.Single(conversation.Turns).IsOpen);
        Assert.False(conversation.IsSending);
        Assert.False(conversation.IsRunning);
        Assert.True(conversation.Pend("Next."));
    }

    private sealed class HeldDispatcher : Ag1.Desktop.Presentation.Shell.IUiDispatcher
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _pending = new();

        public void Post(Action action) => _pending.Enqueue(action);

        public void Draw()
        {
            int count = _pending.Count;
            for (int i = 0; i < count && _pending.TryDequeue(out Action? action); i++)
            {
                action();
            }
        }
    }

    private static TurnResultBody Ended() => new(First, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false);

    private static ConversationTurnBody Turn(bool open) => new(
        First,
        Seq: 10,
        "Sort the notes.",
        PromptTruncated: false,
        [new ConversationAnswerBody(1, open ? string.Empty : "Done.", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100)],
        open ? null : TurnOutcome.EndTurn,
        open ? null : 12,
        open ? null : 2_000);
}
