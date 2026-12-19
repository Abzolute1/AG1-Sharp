using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Goals;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class DeliveryTests
{
    private const string Session = "ses_0000000000000000000000000000000a";
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000a");
    private static readonly GoalRequest Goal = new(["no broken links"], new GoalBudgetBody(ToolCalls: 21));
    private static readonly TurnResultBody Failed = new(First, TurnOutcome.Failed, 0, "", false, "AG1-TOL-019");
    private static readonly TurnResultBody Done = new(First, TurnOutcome.EndTurn, 1, "Done.", false);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_turn_that_could_not_start_its_goal_or_plan_gives_the_words_back(bool plan)
    {
        var failed = new ConversationTurnBody(First, 6, "Review the page", false, [], TurnOutcome.Failed, 8);
        await using ScriptedConnection host = await WithGoalAsync(Failed, failed);
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, Session);
        Assert.False(await ComposerSend.SendAsync(conversation, "Review the page", () => Task.FromResult(true), plan, files: null, plan ? null : Goal));
        await InlineUi.UntilAsync(() => !conversation.IsRunning && conversation.Notice is not null, Ct);
        Assert.StartsWith(plan ? "The plan did not start." : "The goal did not start.", conversation.Notice, StringComparison.Ordinal);
        Assert.Equal(1, host.Count(UiMethods.GoalStart));
        Assert.Equal(0, host.Count(UiMethods.PromptSend));
    }

    [Theory]
    [InlineData(true, null, 0)]
    [InlineData(false, 2, 0)]
    [InlineData(false, null, 1)]
    public async Task A_failure_after_an_accepted_goal_does_not_return_or_replay_its_objective(bool underGoal, int? number, int requests)
    {
        var recorded = new ConversationTurnBody(First, 7, "Review the page", false, [], TurnOutcome.Failed, 9, GoalTurn: number, UnderGoal: underGoal);
        await using ScriptedConnection host = await WithGoalAsync(Failed with { Requests = requests }, recorded);
        await using var conversation = new ConversationViewModel(host.Connection, new InlineUi(), Session);
        Assert.True(await conversation.SendAsync("Review the page", goal: Goal));
        Assert.Equal(1, host.Count(UiMethods.GoalStart));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_follow_up_holds_the_line_until_retried_or_removed(bool retry)
    {
        int starts = 0;
        var end = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], false))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => end.Task)
            .Answer<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, _ => Task.FromResult(Interlocked.Increment(ref starts) == 1 ? Failed : Done)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, Session);
        Task<bool> first = conversation.SendAsync("First");
        await host.UntilAsync(UiMethods.PromptSend, 1);
        Assert.True(await conversation.SendAsync("Review the page", goal: Goal));
        Assert.True(await conversation.SendAsync("Then check the summary", attachments: ["summary.txt"]));
        end.SetResult(Done);
        Assert.True(await first);
        await InlineUi.UntilAsync(() => !conversation.IsRunning && conversation.Queue.Items is [{ Held: true }, _], Ct);
        Assert.Equal(1, host.Count(UiMethods.GoalStart));
        Assert.Equal(1, host.Count(UiMethods.PromptSend));
        ui.Post(() =>
        {
            QueuedPrompt held = conversation.Queue.Items[0];
            Assert.Equal("Not sent", held.Status);
            Assert.Same(Goal, held.Goal);
            if (retry)
            {
                conversation.RetryQueued(held);
                conversation.RetryQueued(held);
            }
            else
            {
                conversation.RemoveQueued(held);
            }
        });

        await host.UntilAsync(UiMethods.PromptSend, 2);
        await InlineUi.UntilAsync(() => !conversation.IsRunning && !conversation.Queue.HasAny, Ct);
        Assert.Equal(retry ? 2 : 1, host.Count(UiMethods.GoalStart));
        Assert.All(host.Bodies<GoalStartBody>(UiMethods.GoalStart), body => Assert.Equal(21, body.Budgets?.ToolCalls));
        Assert.Equal("summary.txt", Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend)[^1].Attachments!));
    }

    [Fact]
    public void Removing_a_duplicate_follow_up_acts_on_the_selected_row_only()
    {
        var queue = new FollowUps();
        queue.Add("Repeat", false);
        queue.Add("Repeat", false);
        QueuedPrompt first = queue.Items[0];
        queue.Remove(queue.Items[1]);
        Assert.Same(first, Assert.Single(queue.Items));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task Only_plain_foreground_text_can_enable_images(bool queued, bool attached, bool expected)
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], false))
            .Answer(UiMethods.PromptSend, Done));
        await using var chat = new ConversationViewModel(host.Connection, new InlineUi(), Session);
        var tools = new Contracts.Model.ImageTool(512, 512, OpenAiModel: "gpt-image-2");
        Assert.True(await ComposerSend.SendAsync(chat, "Draw me a cow with cloud wings", () => Task.FromResult(true),
            plan: false, files: attached ? ["notes"] : null, goal: null, queue: queued, images: tools));
        var sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(expected ? tools : null, sent.Images);
        Assert.False(sent.Images?.Required ?? false);
    }

    [Theory]
    [InlineData("No, make their arm robotic", false, true)]
    [InlineData("no make their arm robotic", false, true)]
    [InlineData("Make it blue", false, true)]
    [InlineData("Create a new image of the coast", false, false)]
    [InlineData("No, make their arm robotic", true, false)]
    [InlineData("Make me have a flanell outfit, preserve my face and all other features", true, false)]
    public async Task A_correction_uses_the_previous_result_unless_the_owner_attached_a_picture(string words, bool attach, bool previous)
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], false))
            .Answer(UiMethods.PromptSend, Done));
        await using var chat = new ConversationViewModel(host.Connection, new InlineUi(), Session);
        var picture = new ConversationImageBody(Contracts.Model.AnswerPictures.ModelImage + "1", Domain.Primitives.Sha256Digest.Compute([7]), 512, 512, "image/png");
        var answer = new AnswerItem("first", 1, "", false, "", false, [], 1, 1, Images: [picture]);
        chat.Turns.Add(new TurnItem("first", 1, "Create a portrait", false, [answer], TurnOutcome.EndTurn, 2));
        var tools = new Contracts.Model.ImageTool(512, 512, LocalPort: 7860);
        Assert.True(await ComposerSend.SendAsync(chat, words, () => Task.FromResult(true), plan: false,
            files: attach ? ["photo.png"] : null, goal: null, images: tools, imageAttached: attach));
        var sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(words, sent.Prompt);
        Assert.NotNull(sent.Images);
        Assert.Equal(previous ? picture.Digest : null, sent.Images.Source?.Digest);
    }

    [Theory]
    [InlineData(true, "What color is my shirt?", true)]
    [InlineData(false, "What color is my shirt?", false)]
    [InlineData(true, "What is a background process?", false)]
    [InlineData(true, "Explain how to sort numbers.", false)]
    public async Task A_photo_edit_can_follow_an_answer_about_an_upload_but_not_an_unrelated_reply(bool verified, string next, bool expected)
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([], false))
            .Answer(UiMethods.PromptSend, Done));
        await using var chat = new ConversationViewModel(host.Connection, new InlineUi(), Session);
        var digest = Domain.Primitives.Sha256Digest.Compute([7]);
        var photo = new Contracts.Model.ImagePart("from-disk.jpg", "image/jpeg", digest, 312, 488);
        var answer = new AnswerItem("first", 1, "A white shirt.", false, "", false, [], 1, 1);
        string uploaded = "What am I wearing?\n" + Contracts.Tools.AttachedImageBlocks.Line(photo, digest);
        chat.Turns.Add(new TurnItem("first", 1, uploaded, false, [answer], TurnOutcome.EndTurn, 2) { UploadedImage = verified ? digest : null });
        chat.Turns.Add(new TurnItem("second", 3, next, false, [answer], TurnOutcome.EndTurn, 4));
        var tools = new Contracts.Model.ImageTool(512, 512, LocalPort: 7860);
        const string words = "Make me have a flanell outfit, preserve my face and all other features";
        Assert.True(await ComposerSend.SendAsync(chat, words, () => Task.FromResult(true), plan: false, files: null, goal: null, images: tools));
        var sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(expected ? digest : (Domain.Primitives.Sha256Digest?)null, sent.Images?.Source?.Digest);
        Assert.Equal(expected ? "previous.jpg" : null, sent.Images?.Source?.Name);
        Assert.Null(sent.Attachments);
    }

    private static Task<ScriptedConnection> WithGoalAsync(TurnResultBody result, ConversationTurnBody turn) =>
        ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([turn], false))
            .Answer(UiMethods.GoalStart, result));
}
