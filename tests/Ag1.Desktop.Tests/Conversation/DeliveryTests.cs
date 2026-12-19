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

    private static Task<ScriptedConnection> WithGoalAsync(TurnResultBody result, ConversationTurnBody turn) =>
        ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([turn], false))
            .Answer(UiMethods.GoalStart, result));
}
