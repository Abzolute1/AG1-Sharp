using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

public sealed class SteeringTests
{
    private const string Words = "Could you also give me a quick status update? 🧭";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_following_request_sees_the_whole_batch_then_the_owner_once_and_restart_keeps_that_order()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor? session = null;
        Task<bool>? delivery = null;
        var model = new ReactiveModel(
            _ =>
            {
                delivery = session!.SteerAsync(session.Record.OpenTurn!.Id, Words, Ct);
                Assert.False(delivery.IsCompleted);
                return ModelScript.Call(("a", "ls", "{\"path\":\"one\"}"), ("b", "ls", "{\"path\":\"two\"}"));
            },
            _ => ModelScript.Say("Both checked."),
            _ => ModelScript.Say("I remember."));
        bench.ModelOverride = model;
        session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("Look at both folders.", Ct);
        Assert.True(await delivery!);
        Assert.Equal((TurnOutcome.EndTurn, 2, "Both checked."), (result.Outcome, result.Requests, result.FinalText));
        Assert.DoesNotContain(model.Requests[0].Messages.OfType<UserMessage>(), static message => string.Equals(message.Text, Words, StringComparison.Ordinal));
        CheckOrder(model.Requests[1]);
        EventPayload[] events = [.. await bench.EventsAsync(session.SessionId)];
        Assert.Single(events.OfType<TurnStarted>());
        ContextRecorded update = Assert.Single(events.OfType<ContextRecorded>(), static item => item.SteeredAfter is not null);
        Assert.Equal((result.TurnId, 1), (update.TurnId, update.SteeredAfter!.Value));
        RecordedMessage message = Assert.Single(update.Messages);
        Assert.Equal(ModelCodec.MessageDigest(new UserMessage(Words)), message.Digest);
        Assert.Null(session.Record.Context.OutputTokens(message.MessageSeq));
        Assert.False(await session.SteerAsync(result.TurnId, Words, Ct));

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, (await reopened.PromptAsync("Remember?", Ct)).Outcome);
        CheckOrder(model.Requests[2]);
        Assert.Null(reopened.Record.Context.OutputTokens(message.MessageSeq));
    }

    [Fact]
    public async Task A_normal_final_answer_can_accept_an_update_in_the_same_turn_and_a_second_one_at_the_next_boundary()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor? session = null;
        var updates = new List<Task<bool>>();
        var model = new ReactiveModel(
            _ =>
            {
                updates.Add(session!.SteerAsync(session.Record.OpenTurn!.Id, Words, Ct));
                return ModelScript.Say("First.");
            },
            _ =>
            {
                updates.Add(session!.SteerAsync(session.Record.OpenTurn!.Id, "Focus on the tests.", Ct));
                return ModelScript.Say("Working.");
            },
            _ => ModelScript.Say("All checked."));
        bench.ModelOverride = model;
        session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("Check the code.", Ct);
        Assert.Equal((TurnOutcome.EndTurn, 3), (result.Outcome, result.Requests));
        bool[] delivered = await Task.WhenAll(updates);
        Assert.Equal([true, true], delivered);
        Assert.Equal(["Check the code.", Words, "Focus on the tests."], model.Requests[^1].Messages.OfType<UserMessage>().Select(static item => item.Text), StringComparer.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<TurnEnded>());
        Assert.Equal([1, 2], events.OfType<ContextRecorded>().Select(static item => item.SteeredAfter).OfType<int>());
    }

    [Fact]
    public async Task A_provider_pause_continues_before_the_owner_update_is_consumed()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor? session = null;
        Task<bool>? delivery = null;
        var model = new ReactiveModel(
            _ =>
            {
                delivery = session!.SteerAsync(session.Record.OpenTurn!.Id, Words, Ct);
                return ModelScript.End(StopReason.PauseTurn, "Still working.");
            },
            _ => ModelScript.Say("First part done."),
            _ => ModelScript.Say("Here is the progress."));
        bench.ModelOverride = model;
        session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("Check the status.", Ct);
        Assert.Equal(3, result.Requests);
        Assert.True(await delivery!);
        Assert.DoesNotContain(model.Requests[1].Messages.OfType<UserMessage>(), static item => string.Equals(item.Text, Words, StringComparison.Ordinal));
        Assert.Equal(Words, model.Requests[2].Messages.OfType<UserMessage>().Last().Text);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(10, true)]
    public async Task Goal_updates_keep_the_same_goal_and_respect_its_remaining_requests(int requests, bool allowed)
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor? session = null;
        Task<bool>? delivery = null;
        var model = new ReactiveModel(
            _ =>
            {
                delivery = session!.SteerAsync(session.Record.OpenTurn!.Id, Words, Ct);
                return ModelScript.Say("First part done.");
            },
            _ => ModelScript.Say("Here is a progress report."));
        await CheckBench.AutonomousAsync(bench, model, "dotnet.exe");
        session = await bench.StartSessionAsync();
        var spec = new GoalSpec("Check the notes.", [], GoalMode.Direct, Budgets: new GoalBudgets(2_000_000, 14_400_000, 500, requests));
        TurnResult result = await session.StartGoalAsync(spec, Ct);
        Assert.Equal(allowed, await delivery!);
        Assert.Equal(allowed ? 2 : 1, result.Requests);
        Assert.Equal(result.Requests, session.Record.ActiveGoal!.Ledger.Spent(normalOnly: false).ModelRequests);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>());
    }

    [Theory]
    [InlineData(StopReason.Refusal, TurnOutcome.Refusal, 3)]
    [InlineData(StopReason.MaxTokens, TurnOutcome.MaxTokens, 3)]
    [InlineData(StopReason.EndTurn, TurnOutcome.EndTurn, 1)]
    [InlineData(StopReason.ToolUse, TurnOutcome.RequestLimit, 1)]
    public async Task An_update_cannot_bypass_a_limit_or_a_refusal_or_leak_into_the_next_turn(StopReason stop, TurnOutcome outcome, int limit)
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { MaxRequestsPerTurn = limit };
        SessionActor? session = null;
        Task<bool>? waiting = null;
        var model = new ReactiveModel(
            _ =>
            {
                waiting = session!.SteerAsync(session.Record.OpenTurn!.Id, Words, Ct);
                return stop == StopReason.ToolUse ? ModelScript.Call(("a", "ls", "{\"path\":\"one\"}")) : ModelScript.End(stop, "Answer.");
            },
            _ => ModelScript.Say("Fresh."));
        bench.ModelOverride = model;
        session = await bench.StartSessionAsync();
        Assert.Equal(outcome, (await session.PromptAsync("Try.", Ct)).Outcome);
        Assert.False(await waiting!);
        Assert.Equal("Fresh.", (await session.PromptAsync("Again.", Ct)).FinalText);
        Assert.DoesNotContain(model.Requests.SelectMany(static request => request.Messages).OfType<UserMessage>(), static message => string.Equals(message.Text, Words, StringComparison.Ordinal));
        Assert.DoesNotContain((await bench.EventsAsync(session.SessionId)).OfType<ContextRecorded>(), static item => item.SteeredAfter is not null);
    }

    [Fact]
    public async Task A_sender_can_withdraw_and_a_stale_turn_an_extra_sender_and_bad_text_never_replace_an_update()
    {
        var queue = new TurnSteering();
        var turn = new TurnId(1);
        Assert.False(await queue.SendAsync(turn, Words, Ct));
        queue.Open(turn);
        Assert.False(await queue.SendAsync(new TurnId(2), Words, Ct));
        await Assert.ThrowsAsync<MalformedValueException>(() => queue.SendAsync(turn, "   ", Ct));
        await Assert.ThrowsAsync<MalformedValueException>(() => queue.SendAsync(turn, new string('x', ContextRecorded.MaxSteeringChars + 1), Ct));
        using var withdraw = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<bool> first = queue.SendAsync(turn, Words, withdraw.Token);
        Assert.False(await queue.SendAsync(turn, "Another.", Ct));
        await withdraw.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Task<bool> second = queue.SendAsync(turn, Words, Ct);
        Assert.False(second.IsCompleted);
        queue.Close();
        Assert.False(await second);
        Assert.False(await queue.SendAsync(turn, Words, Ct));
    }

    private static void CheckOrder(ModelRequest request)
    {
        ModelMessage[] messages = [.. request.Messages];
        UserMessage update = Assert.Single(messages.OfType<UserMessage>(), static item => string.Equals(item.Text, Words, StringComparison.Ordinal));
        int index = Array.IndexOf(messages, update);
        Assert.True(index >= 2);
        Assert.IsType<ToolResultMessage>(messages[index - 2]);
        Assert.IsType<ToolResultMessage>(messages[index - 1]);
    }
}
