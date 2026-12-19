using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class SteeringComposerTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000a");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Words = "Can you also give me a quick status update?";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Enter_steers_the_visible_turn_without_restarting_the_model_and_only_a_recorded_message_leaves_the_draft(bool recorded)
    {
        var accept = new TaskCompletionSource<TurnSteerResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConversationBody shown = Page();
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Volatile.Read(ref shown)))
            .Answer<TurnSteerBody, TurnSteerResultBody>(UiMethods.TurnSteer, _ => accept.Task));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        Task<bool> sent = SendAsync(conversation);
        await host.UntilAsync(UiMethods.TurnSteer, 1);
        Assert.Contains(Words, conversation.Update.Status, StringComparison.Ordinal);
        Assert.Equal(new TurnSteerBody(Session, First, Words), Assert.Single(host.Bodies<TurnSteerBody>(UiMethods.TurnSteer)));
        Assert.False(sent.IsCompleted);
        Assert.False(await SendAsync(conversation));
        Assert.Equal(1, host.Count(UiMethods.TurnSteer));
        if (recorded)
        {
            Volatile.Write(ref shown, Page(Words));
        }

        accept.SetResult(new TurnSteerResultBody(recorded));
        Assert.Equal(recorded, await sent);
        if (recorded)
        {
            Assert.Null(conversation.Update.Status);
            await host.UntilAsync(UiMethods.ConversationRead, 2);
        }
        else
        {
            Assert.Contains("draft", conversation.Update.Status, StringComparison.Ordinal);
        }

        Assert.Empty(conversation.Queue.Items);
        Assert.Equal(0, host.Count(UiMethods.PromptSend));
        Assert.Equal(0, host.Count(UiMethods.TurnStop));
    }

    [Fact]
    public async Task Updates_appear_between_the_right_groups_on_reopening_a_chat_and_are_never_new_turns()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(UiMethods.ConversationRead, Page(Words)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        TranscriptBlock[] blocks = [.. conversation.Transcript.Blocks.Where(static item => item is PromptBlock or WorkBlock)];
        Assert.Collection(blocks,
            block => Assert.True(Assert.IsType<PromptBlock>(block).StartsTurn),
            block => Assert.IsType<WorkBlock>(block),
            block =>
            {
                var update = Assert.IsType<PromptBlock>(block);
                Assert.Equal(Words, update.Text);
                Assert.False(update.StartsTurn);
                Assert.StartsWith("conversation.update.", update.AutomationId, StringComparison.Ordinal);
            },
            block => Assert.IsType<WorkBlock>(block));
        Assert.Single(conversation.Turns);
        Assert.Equal(4, blocks.Select(static block => block.Key).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Attached_files_plans_slash_commands_and_long_messages_retain_their_own_turn()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(UiMethods.ConversationRead, Page()));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        static Task<bool> Ready() => Task.FromResult(true);
        Assert.True(await ComposerSend.SendAsync(conversation, "With a file.", Ready, false, ["file.txt"], null));
        Assert.True(await ComposerSend.SendAsync(conversation, "Plan this.", Ready, true, null, null));
        Assert.True(await ComposerSend.SendAsync(conversation, "/review code", Ready, false, null, null));
        Assert.True(await ComposerSend.SendAsync(conversation, new string('x', ContextRecorded.MaxSteeringChars + 1), Ready, false, null, null));
        Assert.Equal(4, conversation.Queue.Items.Count);
        Assert.Equal("file.txt", Assert.Single(conversation.Queue.Items[0].Attachments!));
        Assert.True(conversation.Queue.Items[1].PlanFirst);
        Assert.Equal(0, host.Count(UiMethods.TurnSteer));
    }

    private static Task<bool> SendAsync(ConversationViewModel conversation) =>
        ComposerSend.SendAsync(conversation, "  " + Words + " ", static () => throw new InvalidOperationException("A running model is ready."), false, null, null);

    private static ConversationBody Page(string? update = null)
    {
        ConversationAnswerBody first = new(1, string.Empty, false, string.Empty, false, ["ls"], StopReason.ToolUse, 10, 10, 100) { Steering = update };
        return new ConversationBody([new ConversationTurnBody(First, 10, "Look at both folders.", false,
            update is null ? [first] : [first, first with { Request = 2, Steering = null }], null, null, null)], More: false);
    }
}
