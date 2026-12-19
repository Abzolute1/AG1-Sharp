using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers.Pricing;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The decision card's request (the owner, 2026-12-10). A plain turn of the owner's that ends with an answer whose last paragraph asks
/// something is followed by one small request to the same model, whose only content is the end of the answer and the instruction, with
/// <c>submit_offer</c> its only tool; a call within the bounds is recorded as <c>offer.made</c> before the turn ends, and what the request
/// used is counted. No request is made for a turn that failed, was stopped or ended at a limit, a goal's turn, a turn that left a question
/// of permission open, or an answer that does not ask. Every failure of the request ends in no offer and changes nothing else. The owner's
/// next message answers the offer: pressed, with its choice; typed, without; and the model is given the same message either way.
/// </summary>
public sealed class DecisionOfferTests
{
    private const string Asking = "The update fixes the crash on start, but it restarts the service.\n\nShall I install it now, or wait for 2.1?";
    private const string Valid = "{\"question\":\"Install the update now?\",\"explanation\":\"The update fixes the crash on start, but it restarts the service.\",\"choices\":[\"Install now\",\"Wait for 2.1\"]}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<ModelEvent> Offer(string arguments) => ModelScript.Call(("o1", DecisionOffer.ToolName, arguments));

    private static async Task<KernelBench> BenchAsync(params IReadOnlyList<ModelEvent>[] responses)
    {
        KernelBench bench = await KernelBench.CreateAsync(responses);
        bench.Options = bench.Options with { OffersDecisions = true };
        return bench;
    }

    [Fact]
    public async Task A_malformed_decision_does_not_erase_its_reported_usage()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say(Asking), [new Usage(75, 2)]);
        bench.Options = bench.Options with { Metered = new MeteredModel("yours", "some-model", null) };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Is there an update?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OfferMade>());
        ModelUsageRecorded used = Assert.Single(events.OfType<ModelUsageRecorded>(), static one => one.Source == ModelUsageSource.Decision);
        Assert.Equal((75L, 2L), (used.FreshInput, used.Output));
    }

    [Fact]
    public async Task An_answer_that_asks_is_followed_by_one_small_request_and_its_offer_is_recorded_before_the_turn_ends()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say(Asking), Offer(Valid));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Is there an update?", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 1, Asking), (result.Outcome, result.Requests, result.FinalText));
        ModelRequest asked = bench.Model.Requests[1];
        Assert.Equal(DecisionOffer.Instruction, asked.System);
        Assert.Equal(DecisionOffer.ToolName, Assert.Single(asked.Tools).Name);
        Assert.Equal("<answer>\n" + Asking + "\n</answer>", Assert.IsType<UserMessage>(Assert.Single(asked.Messages)).Text);
        Assert.DoesNotContain("Is there an update?", Assert.IsType<UserMessage>(asked.Messages[0]).Text, StringComparison.Ordinal);

        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        Assert.Equal([EventTypes.OfferMade, EventTypes.TurnEnded], types.TakeLast(2), StringComparer.Ordinal);
        OfferMade offer = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<OfferMade>());
        Assert.Equal(new OfferMade(result.TurnId, "Install the update now?", "The update fixes the crash on start, but it restarts the service.", ["Install now", "Wait for 2.1"]), offer with { ElapsedMs = null });
        Assert.Equal(offer, session.Record.Offers.Open);

        // Nothing of the request enters the session's conversation: the next request holds the answer, never the offer.
        Assert.DoesNotContain(bench.Model.Requests[0].Tools, static tool => string.Equals(tool.Name, DecisionOffer.ToolName, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_request_is_counted_in_the_sessions_usage_under_the_turns_last_request()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say(Asking), Offer(Valid));
        bench.Options = bench.Options with { Metered = new MeteredModel("yours", "some-model", null) };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Is there an update?", Ct);

        ModelUsageRecorded[] usage = [.. (await bench.EventsAsync(session.SessionId)).OfType<ModelUsageRecorded>()];
        Assert.Equal([ModelUsageSource.Answer, ModelUsageSource.Decision], usage.Select(static one => one.Source));
        Assert.Equal([(1, 100L, 10L), (1, 100L, 20L)], usage.Select(static one => (one.Request, one.FreshInput, one.Output)));
        Assert.Equal(2L, Assert.Single(await bench.Reader.ListUsageAsync(session.SessionId, "0001-01-01", "9999-12-31", Ct)).Requests);
    }

    public static TheoryData<string> Endings => new()
    {
        "Done. The tests pass.",
        "Which do you prefer?\n\n```\nvar x = 1;\n```",
        "Is it fixed? Yes: the tests pass now.",
        string.Empty,
    };

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task An_answer_that_does_not_end_by_asking_makes_no_request(string answer)
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say(answer), Offer(Valid));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Go", Ct);

        Assert.Single(bench.Model.Requests);
        Assert.DoesNotContain(EventTypes.OfferMade, await bench.TypesAsync(session.SessionId), StringComparer.Ordinal);
    }

    public static TheoryData<StopReason> Limits => [StopReason.MaxTokens, StopReason.Refusal];

    [Theory]
    [MemberData(nameof(Limits))]
    public async Task A_turn_that_ended_at_a_limit_or_was_declined_makes_no_request(StopReason stop)
    {
        await using KernelBench bench = await BenchAsync(ModelScript.End(stop, Asking), Offer(Valid));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Go", Ct);

        Assert.Single(bench.Model.Requests);
        Assert.DoesNotContain(EventTypes.OfferMade, await bench.TypesAsync(session.SessionId), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_turn_cut_at_its_request_limit_or_failed_makes_no_request()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Call(("c1", "ls", "{\"path\":\".\"}")), Offer(Valid));
        bench.Options = bench.Options with { MaxRequestsPerTurn = 1 };
        SessionActor cut = await bench.StartSessionAsync();
        Assert.Equal(TurnOutcome.RequestLimit, (await cut.PromptAsync("Go", Ct)).Outcome);
        Assert.Single(bench.Model.Requests);

        bench.Answer([new TextDelta(Asking), new Error(ErrorClass.External, "AG1-PRV-099")], Offer(Valid));
        bench.Options = bench.Options with { MaxRequestsPerTurn = null };
        SessionActor failed = await bench.StartSessionAsync();
        Assert.Equal(TurnOutcome.Failed, (await failed.PromptAsync("Go", Ct)).Outcome);
        Assert.Single(bench.Model.Requests);
        Assert.DoesNotContain(EventTypes.OfferMade, await bench.TypesAsync(failed.SessionId), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Without_the_hosts_setting_no_request_is_made_as_for_a_subagent_and_the_replay_fixtures()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say(Asking), Offer(Valid));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Is there an update?", Ct);

        Assert.Single(bench.Model.Requests);
    }

    [Fact]
    public async Task A_goals_turn_makes_no_request()
    {
        var model = new ReactiveModel(_ => ModelScript.Say(Asking), _ => Offer(Valid));
        KernelBench bench = await KernelBench.CreateAsync();
        await using (bench)
        {
            bench.Options = bench.Options with { OffersDecisions = true };
            await CheckBench.AutonomousAsync(bench, model, "dotnet.exe");
            SessionActor session = await bench.StartSessionAsync();

            await session.StartGoalAsync(new GoalSpec("Tidy the notes", [], GoalMode.Direct), Ct);

            Assert.Single(model.Requests);
            Assert.DoesNotContain(EventTypes.OfferMade, await bench.TypesAsync(session.SessionId), StringComparer.Ordinal);
        }
    }

    [Fact]
    public async Task A_turn_that_left_a_permission_open_one_the_harness_started_or_one_stopped_is_not_followed()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say("Hello."));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Hi", Ct);
        SessionRecord record = session.Record;
        KernelOptions on = bench.Options;
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        Assert.True(DecisionOffer.Follows(on, continuesGoal: false, record, TurnOutcome.EndTurn, blockedOnApproval: false, Asking, Ct));
        Assert.False(DecisionOffer.Follows(on, continuesGoal: false, record, TurnOutcome.EndTurn, blockedOnApproval: true, Asking, Ct));
        Assert.False(DecisionOffer.Follows(on, continuesGoal: true, record, TurnOutcome.EndTurn, blockedOnApproval: false, Asking, Ct));
        Assert.False(DecisionOffer.Follows(on, continuesGoal: false, record, TurnOutcome.EndTurn, blockedOnApproval: false, Asking, stopped.Token));
        Assert.False(DecisionOffer.Follows(on, continuesGoal: false, record, TurnOutcome.Cancelled, blockedOnApproval: false, Asking, Ct));
        Assert.False(DecisionOffer.Follows(on with { OffersDecisions = false }, continuesGoal: false, record, TurnOutcome.EndTurn, blockedOnApproval: false, Asking, Ct));
    }

    public static TheoryData<string, IReadOnlyList<ModelEvent>> Failures => new()
    {
        { "no call", ModelScript.Say("Install now or wait.") },
        { "a call of another tool", ModelScript.Call(("o1", "submit_summary", Valid)) },
        { "two calls", ModelScript.Call(("o1", DecisionOffer.ToolName, Valid), ("o2", DecisionOffer.ToolName, Valid)) },
        { "one choice", Offer("{\"question\":\"Install now?\",\"explanation\":\"Why.\",\"choices\":[\"Yes\"]}") },
        { "four choices", Offer("{\"question\":\"Install now?\",\"explanation\":\"Why.\",\"choices\":[\"A\",\"B\",\"C\",\"D\"]}") },
        { "a long choice", Offer("{\"question\":\"Install now?\",\"explanation\":\"Why.\",\"choices\":[\"Yes\",\"" + new string('n', 41) + "\"]}") },
        { "a long question", Offer("{\"question\":\"" + new string('q', 141) + "\",\"explanation\":\"Why.\",\"choices\":[\"Yes\",\"No\"]}") },
        { "a long explanation", Offer("{\"question\":\"Install now?\",\"explanation\":\"" + new string('e', 281) + "\",\"choices\":[\"Yes\",\"No\"]}") },
        { "markup in a choice", Offer("{\"question\":\"Install now?\",\"explanation\":\"Why.\",\"choices\":[\"**Yes**\",\"No\"]}") },
        { "a choice not text", Offer("{\"question\":\"Install now?\",\"explanation\":\"Why.\",\"choices\":[\"Yes\",2]}") },
        { "no explanation", Offer("{\"question\":\"Install now?\",\"choices\":[\"Yes\",\"No\"]}") },
        { "arguments not JSON", Offer("{\"question\":") },
        { "a provider's error", [new Error(ErrorClass.Transient, "AG1-PRV-017")] },
        { "an answer cut", [new ToolCallStart("o1", DecisionOffer.ToolName), new ToolCallArgsDelta("o1", "{\"question\""), new Stop(StopReason.MaxTokens)] },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Every_failure_of_the_request_ends_in_no_offer_and_the_answer_stands(string what, IReadOnlyList<ModelEvent> answer)
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say(Asking), answer, ModelScript.Say("Fine."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Is there an update?", Ct);
        await session.PromptAsync("Thanks", Ct);

        Assert.True(bench.Model.Requests.Count == 3, what);
        Assert.Equal((TurnOutcome.EndTurn, Asking), (result.Outcome, result.FinalText));
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        Assert.DoesNotContain(EventTypes.OfferMade, types, StringComparer.Ordinal);
        Assert.DoesNotContain(EventTypes.OfferAnswered, types, StringComparer.Ordinal);
        Assert.Null(session.Record.Offers.Open);
    }

    [Fact]
    public async Task A_model_that_has_no_answer_left_ends_in_no_offer()
    {
        // The scripted model has nothing more to say: its stream throws, as a provider that fails outright would.
        await using KernelBench bench = await BenchAsync(ModelScript.Say(Asking));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Is there an update?", Ct);

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.DoesNotContain(EventTypes.OfferMade, await bench.TypesAsync(session.SessionId), StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_owner_stopping_the_turn_while_the_replies_are_asked_for_ends_in_no_offer()
    {
        using var stop = new CancellationTokenSource();
        var model = new ReactiveModel(
            _ => ModelScript.Say(Asking),
            _ =>
            {
                stop.Cancel();
                return Offer(Valid);
            });
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { OffersDecisions = true };
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        try
        {
            await session.PromptAsync("Is there an update?", stop.Token);
        }
        catch (OperationCanceledException)
        {
            // The owner's stop may reach the caller too: what matters is the journal.
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, model.Requests.Count);
        Assert.Empty(events.OfType<OfferMade>());
        Assert.Single(events.OfType<TurnEnded>());
    }

    [Fact]
    public async Task A_pressed_reply_is_recorded_as_chosen_a_typed_one_as_the_owners_own_and_the_model_is_given_the_same_message()
    {
        await using KernelBench pressed = await BenchAsync(ModelScript.Say(Asking), Offer(Valid), ModelScript.Say("Installed."));
        await using KernelBench typed = await BenchAsync(ModelScript.Say(Asking), Offer(Valid), ModelScript.Say("Installed."));
        SessionActor first = await pressed.StartSessionAsync();
        SessionActor second = await typed.StartSessionAsync();

        TurnResult asked = await first.PromptAsync("Is there an update?", Ct);
        await second.PromptAsync("Is there an update?", Ct);
        TurnResult chose = await first.PromptAsync("Install now", new OfferPick(asked.TurnId, 0), Ct);
        TurnResult wrote = await second.PromptAsync("Install now", Ct);

        OfferAnswered byPress = Assert.Single((await pressed.EventsAsync(first.SessionId)).OfType<OfferAnswered>());
        OfferAnswered byWords = Assert.Single((await typed.EventsAsync(second.SessionId)).OfType<OfferAnswered>());
        Assert.Equal(new OfferAnswered(asked.TurnId, chose.TurnId, 0), byPress);
        Assert.Equal(new OfferAnswered(asked.TurnId, wrote.TurnId), byWords);
        Assert.Null(first.Record.Offers.Open);
        Assert.Null(second.Record.Offers.Open);

        // The answer is written with the turn's start, in its batch; the model's request is the same byte for byte.
        IReadOnlyList<string> types = await pressed.TypesAsync(first.SessionId);
        Assert.Equal(EventTypes.TurnStarted, types[types.ToList().IndexOf(EventTypes.OfferAnswered) - 1]);
        Assert.Equal(ModelCodec.RequestDigest(pressed.Model.Requests[2]), ModelCodec.RequestDigest(typed.Model.Requests[2]));
        Assert.Equal("Install now", pressed.Model.Requests[2].Messages.OfType<UserMessage>().Last().Text.Split('\n').Last(static line => line.Length > 0).Trim());
    }

    [Fact]
    public async Task A_press_whose_words_are_not_its_replys_or_of_another_offer_is_recorded_as_the_owners_own_words()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say(Asking), Offer(Valid), ModelScript.Say(Asking), Offer(Valid), ModelScript.Say("Ok."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult first = await session.PromptAsync("Is there an update?", Ct);
        TurnResult second = await session.PromptAsync("Install now, please", new OfferPick(first.TurnId, 0), Ct);
        TurnResult third = await session.PromptAsync("Install now", new OfferPick(first.TurnId, 0), Ct);

        Assert.Equal(
            [new OfferAnswered(first.TurnId, second.TurnId), new OfferAnswered(second.TurnId, third.TurnId)],
            (await bench.EventsAsync(session.SessionId)).OfType<OfferAnswered>());
    }

    [Fact]
    public async Task A_message_with_no_offer_waiting_records_no_answer_and_a_reopened_session_still_has_its_open_offer()
    {
        await using KernelBench bench = await BenchAsync(ModelScript.Say("Hello."), ModelScript.Say(Asking), Offer(Valid));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Hi", Ct);
        TurnResult asked = await session.PromptAsync("Is there an update?", Ct);
        Assert.DoesNotContain(EventTypes.OfferAnswered, await bench.TypesAsync(session.SessionId), StringComparer.Ordinal);

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);

        Assert.Equal(asked.TurnId, reopened.Record.Offers.Open?.TurnId);
    }

    [Fact]
    public void An_offers_texts_are_made_one_line_and_the_end_of_a_long_answer_is_given_without_a_broken_word()
    {
        string answer = string.Concat(Enumerable.Repeat("word ", 1_000)) + "Shall I?";
        string tail = QuestionEnding.Tail(answer);

        Assert.True(tail.Length <= QuestionEnding.TailChars);
        Assert.StartsWith("word ", tail, StringComparison.Ordinal);
        Assert.EndsWith("Shall I?", tail, StringComparison.Ordinal);
        Assert.Equal("Install now", DecisionOffer.OneLine("  Install\n now "));
        Assert.True(QuestionEnding.Asks("Proceed? **"));
        Assert.True(QuestionEnding.Asks("Voulez-vous continuer ?"));
        Assert.True(QuestionEnding.Asks("続けますか？"));
        Assert.False(QuestionEnding.Asks("Proceed? Done."));
    }
}
