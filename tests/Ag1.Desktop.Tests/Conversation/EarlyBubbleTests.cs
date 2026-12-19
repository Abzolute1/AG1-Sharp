using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The owner's bubble is in the chat as the message leaves (the owner, 2026-12-13: "my bubble should appear inside that chat in
/// milliseconds even if the model hasn't reacted to it yet"), against a scripted Host whose model check and turn are held on purpose: the
/// bubble is there before the model on this PC is checked and before the Host is asked; a model that cannot start or a Host that refuses
/// takes it back and the words are given back; the Host's record takes its place with no second bubble and no fade, the stream after it;
/// a follow-up behind a running turn waits in the queue as before; a connection that ends after the turn was seen does not give the words
/// back. The Host's turns are test data.
/// </summary>
public sealed class EarlyBubbleTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly TurnId Earlier = TurnId.Parse("trn_00000000000000000000000000000009");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000a");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_late_failure_and_its_files_stay_in_the_original_chat_across_switches_and_reconnection()
    {
        var drafts = new ComposerDrafts();
        Assert.Empty(drafts.SwitchTo("first", string.Empty));
        AttachedFile pasted = drafts.FilesFor("first").Paste("pasted words", "note.txt");
        _ = drafts.FilesFor("first").Take();
        Assert.Empty(drafts.SwitchTo(null, "new words"));
        Assert.Empty(drafts.SwitchTo("second", string.Empty));
        Assert.Null(drafts.ReturnTo("first", "original", "other draft"));
        drafts.FilesFor("first").Restore([pasted]);
        Assert.Empty(drafts.FilesFor("second").Items);
        Assert.Equal("original" + Environment.NewLine + "new words", drafts.SwitchTo("first", "other draft"));
        Assert.Same(pasted, Assert.Single(drafts.FilesFor("first").Items));
        Assert.Equal("other draft", drafts.SwitchTo("second", string.Empty));
        Assert.Equal("failed" + Environment.NewLine + "next", drafts.ReturnTo("second", "failed", "next"));
        Assert.Empty(drafts.SwitchTo("first", string.Empty));
    }

    [Fact]
    public async Task The_bubble_is_in_the_chat_before_the_model_is_checked_and_the_Hosts_record_takes_its_place_with_no_second()
    {
        var turnEnds = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConversationBody read = new([Recorded(Earlier, 5, "Earlier.", open: false)], More: false);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Volatile.Read(ref read)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => turnEnds.Task));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool> sent = ComposerSend.SendAsync(conversation, "  Sort the notes.  ", () => ready.Task, plan: false, files: null, goal: null);

        // In the same turn as the send: the bubble, last, and nothing asked of the Host yet.
        PromptBlock early = ui.Read(() => Assert.IsType<PromptBlock>(conversation.Transcript.Blocks[^1]));
        Assert.Equal(("Sort the notes.", PendingPrompt.TurnId, false), (early.Text, early.TurnId, sent.IsCompleted));
        Assert.Equal(0, host.Count(UiMethods.PromptSend));

        ready.SetResult(true);
        await host.UntilAsync(UiMethods.PromptSend, 1);
        Volatile.Write(ref read, new ConversationBody([Recorded(Earlier, 5, "Earlier.", open: false), Recorded(First, 10, "Sort the notes.", open: true)], More: false));
        conversation.OnEvent(Journal(EventTypes.TurnStarted));
        await InlineUi.UntilAsync(conversation, static view => view.Transcript.Turns.Count == 2, Ct);

        // One bubble, the turn's own, in the early one's place after the earlier turn, put there unfaded.
        IReadOnlyList<TranscriptBlock> blocks = ui.Read(() => conversation.Transcript.Blocks.ToList());
        Assert.Equal([(TypedId.Format(Earlier), "Earlier."), (TypedId.Format(First), "Sort the notes.")], blocks.OfType<PromptBlock>().Select(static block => (block.TurnId, block.Text)));
        PromptBlock own = blocks.OfType<PromptBlock>().Last();
        Assert.True(blocks.ToList().IndexOf(own) > blocks.ToList().FindIndex(static block => block is AnswerBlock));
        Assert.False(own.TakeEntrance());
        Assert.Null(ui.Read(() => conversation.Transcript.Pending.Block));

        Volatile.Write(ref read, new ConversationBody([Recorded(Earlier, 5, "Earlier.", open: false), Recorded(First, 10, "Sort the notes.", open: false)], More: false));
        turnEnds.SetResult(new TurnResultBody(First, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false));
        Assert.True(await sent);
        await InlineUi.UntilAsync(conversation, static view => view.Transcript.Open is null && !view.IsSending, Ct);
        Assert.Single(ui.Read(() => conversation.Transcript.Blocks.OfType<PromptBlock>().Where(static block => !string.Equals(block.TurnId, TypedId.Format(Earlier), StringComparison.Ordinal)).ToList()));
    }

    [Fact]
    public async Task What_streams_before_the_Hosts_record_comes_after_the_bubble_which_stays_one()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        Assert.True(ui.Read(() => conversation.Pend("Sort the notes.")));

        conversation.OnEvent(new Envelope(EnvelopeKind.Event, 0, UiMethods.TurnText, IpcBody.Encode(new TurnTextBody(Session, First, "On it."))));
        await InlineUi.UntilAsync(() => conversation.Transcript.Blocks.OfType<AnswerBlock>().Any(), Ct);

        Assert.Collection(
            ui.Read(() => conversation.Transcript.Blocks.ToList()),
            static block => Assert.Equal((TypedId.Format(First), "Sort the notes."), (Assert.IsType<PromptBlock>(block).TurnId, ((PromptBlock)block).Text)),
            static block => Assert.Equal("On it.", Assert.IsType<AnswerBlock>(block).Document.ToString()),
            static block => Assert.IsType<StatusBlock>(block));
        Assert.Null(ui.Read(() => conversation.Transcript.Pending.Block));
    }

    [Fact]
    public async Task A_model_that_cannot_start_takes_the_bubble_back_and_nothing_reaches_the_Host()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool> sent = ComposerSend.SendAsync(conversation, "Sort the notes.", () => ready.Task, plan: false, files: null, goal: null);
        Assert.Single(ui.Read(() => conversation.Transcript.Blocks.OfType<PromptBlock>().ToList()));
        ready.SetResult(false);

        Assert.False(await sent);
        Assert.Empty(ui.Read(() => conversation.Transcript.Blocks.ToList()));
        Assert.Equal(0, host.Count(UiMethods.PromptSend));
    }

    [Fact]
    public async Task A_message_the_Host_refuses_takes_the_bubble_back_and_says_why()
    {
        // prompt.send has no answer: the Host refuses it.
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        Assert.False(await ComposerSend.SendAsync(conversation, "Sort the notes.", static () => Task.FromResult(true), plan: false, files: null, goal: null));

        Assert.Empty(ui.Read(() => conversation.Transcript.Blocks.OfType<PromptBlock>().ToList()));
        Assert.StartsWith("Your message was not sent.", ui.Read(() => conversation.Notice), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_explicitly_queued_follow_up_behind_a_running_turn_waits_in_the_queue_with_no_bubble()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Recorded(First, 10, "Sort the notes.", open: true)], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        Assert.True(await ComposerSend.SendAsync(conversation, "Then run the tests.", static () => Task.FromResult(true), plan: false, files: null, goal: null, queue: true));

        Assert.Equal(["Then run the tests."], ui.Read(() => conversation.Queue.Items.Select(static item => item.Text).ToList()));
        Assert.Equal(["Sort the notes."], ui.Read(() => conversation.Transcript.Blocks.OfType<PromptBlock>().Select(static block => block.Text).ToList()));
        Assert.Equal(0, host.Count(UiMethods.PromptSend));
    }

    [Fact]
    public async Task A_connection_that_ends_after_the_turn_was_seen_keeps_the_message_taken()
    {
        var turnEnds = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConversationBody read = new([], More: false);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Volatile.Read(ref read)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => turnEnds.Task));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        Task<bool> sent = ComposerSend.SendAsync(conversation, "Sort the notes.", static () => Task.FromResult(true), plan: false, files: null, goal: null);
        await host.UntilAsync(UiMethods.PromptSend, 1);
        Volatile.Write(ref read, new ConversationBody([Recorded(First, 10, "Sort the notes.", open: true)], More: false));
        conversation.OnEvent(Journal(EventTypes.TurnStarted));
        await InlineUi.UntilAsync(conversation, static view => view.Transcript.Pending.Block is null && view.Transcript.Turns.Count == 1, Ct);

        await host.Connection.DisposeAsync();

        Assert.True(await sent);
        Assert.Equal([TypedId.Format(First)], ui.Read(() => conversation.Transcript.Blocks.OfType<PromptBlock>().Select(static block => block.TurnId).ToList()));
        turnEnds.SetResult(new TurnResultBody(First, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false));
    }

    [Theory]
    [InlineData(false, "Creating image")]
    [InlineData(true, "Editing image")]
    public async Task A_direct_image_shows_one_live_line_until_the_result_arrives(bool editing, string expected)
    {
        var image = new TaskCompletionSource<ImageCanvasBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], More: false))
            .Answer<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, _ => image.Task));
        var ui = new InlineUi();
        await using var chat = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await chat.LoadAsync(Ct);
        var request = new ImageRenderBody(ImageStudio.Local, "A cow with cloud wings", 512, 512, Port: 7860);
        Task<ImageCanvasBody> sent = chat.RenderImageAsync(editing ? request with { Source = new byte[] { 1 } } : request, Ct);

        try
        {
            await host.UntilAsync(ImageMethods.Render, 1);
            await InlineUi.UntilAsync(chat, static view => view.IsRenderingImage, Ct);
            Assert.True(chat.IsRunning);
            List<TranscriptBlock> blocks = ui.Read(() => chat.Transcript.Blocks.ToList());
            Assert.Equal(request.Prompt, Assert.IsType<PromptBlock>(blocks[0]).Text);
            var line = Assert.IsType<StatusBlock>(blocks[1]);
            Assert.Equal(expected, line.AutomationName);
            line.Tick(line.Since.AddMinutes(6));
            Assert.Equal(expected, line.Text);
            Assert.Equal(2, blocks.Count);
        }
        finally
        {
            image.TrySetResult(new ImageCanvasBody(1, 1, new byte[] { 1 }, 1, 1, new byte[4], false));
        }

        await sent;
        await InlineUi.UntilAsync(chat, static view => !view.IsRenderingImage && !view.IsRunning, Ct);
        Assert.Empty(ui.Read(() => chat.Transcript.Blocks.ToList()));
    }

    [Fact]
    public void A_saved_image_takes_the_pending_turn_without_leaving_a_stale_status()
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        Assert.True(transcript.Pending.Show("An otter"));
        transcript.Pending.Rendering("An otter", editing: false);
        transcript.Pending.Rendering("An otter", editing: true);
        Assert.Single(transcript.Blocks.OfType<StatusBlock>());
        transcript.Text(TypedId.Format(First), "Done");
        Assert.Null(transcript.Pending.Block);
        Assert.Single(transcript.Blocks.OfType<PromptBlock>());
        Assert.DoesNotContain(transcript.Blocks, static block => block.TurnId is PendingPrompt.TurnId);
        transcript.Pending.Rendered();
        Assert.Single(transcript.Blocks.OfType<StatusBlock>());
    }

    private static Envelope Journal(string type) =>
        new(EnvelopeKind.Event, 0, UiMethods.JournalEvent, IpcBody.Encode(new JournalEventBody(11, StreamId.ForSession(Session).ToString(), 2, type, 1, DateTimeOffset.UnixEpoch, IpcBody.Encode(new EmptyBody()))));

    private static ConversationTurnBody Recorded(TurnId turn, long seq, string prompt, bool open) => new(
        turn,
        seq,
        prompt,
        PromptTruncated: false,
        [new ConversationAnswerBody(1, open ? string.Empty : "Done.", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100)],
        open ? null : TurnOutcome.EndTurn,
        open ? null : seq + 2,
        open ? null : 2_000);
}
