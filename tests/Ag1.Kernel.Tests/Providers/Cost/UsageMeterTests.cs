using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers.Pricing;
using Ag1.Journal.Rows;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Providers.Cost;

/// <summary>
/// The cost meter in a turn (2026-12-03): every answered request is recorded with its tokens, each counted once, and its exact cost at
/// the rates in force, which are kept with it; a model with no known price is recorded in tokens only; the journal sums them per day,
/// session and model; and a request that would start beyond the owner's spend limit is not compiled, sent or recorded.
/// </summary>
public sealed class UsageMeterTests
{
    private static readonly ModelPrice Opus = new("USD", [new PricePeriod(null, null, new TokenRates(4_000_000, 20_000_000, 200_000, 5_000_000, 8_000_000))]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_answered_request_is_recorded_with_its_tokens_its_exact_cost_and_the_rates_it_was_priced_at()
    {
        IReadOnlyList<ModelEvent> answer = [new TextDelta("Done."), new Usage(12_000, 186, CachedInput: 4_000, CacheWrite: 7_000, CacheWriteLong: 1_000), new Usage(0, 1_000, Reasoning: 1_024), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer);
        bench.Options = bench.Options with { Metered = new MeteredModel("anthropic", "claude-opus-5-5", Opus) };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ModelUsageRecorded usage = Assert.Single(events.OfType<ModelUsageRecorded>());
        Assert.Equal(events.ToList().IndexOf(events.OfType<TurnModelResponded>().Single()) + 1, events.ToList().IndexOf(usage));
        Assert.Equal(("anthropic", "claude-opus-5-5", "2026-01-01", 1), (usage.Provider, usage.Model, usage.Day, usage.Request));
        Assert.Equal((1_000L, 4_000L, 7_000L, 1_000L, 1_186L, 1_024L), (usage.FreshInput, usage.CacheRead, usage.CacheWrite, usage.CacheWriteLong, usage.Output, usage.Reasoning));
        Assert.Equal(("USD", 4_000_000_000L + 800_000_000L + 30_000_000_000L + 8_000_000_000L + 23_720_000_000L, false), (usage.Currency, usage.CostPicos!.Value, usage.AtMost));
        Assert.Equal(Opus.Periods[0].Rates, usage.Rates);

        UsageDayRow day = Assert.Single(await bench.Reader.ListUsageAsync(null, "2026-01-01", "2026-01-01", Ct));
        Assert.Equal((session.SessionId, session.SessionId, 1L, 1L, 0L, usage.CostPicos!.Value), (day.SessionId, day.RootSessionId, day.Requests, day.PricedRequests, day.Unpriced, day.CostPicos));
    }

    [Fact]
    public async Task A_model_with_no_known_price_is_counted_in_tokens_and_never_at_a_cost_of_nothing()
    {
        IReadOnlyList<ModelEvent> answer = [new TextDelta("Done."), new Usage(900, 40), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer, answer);
        bench.Options = bench.Options with { Metered = new MeteredModel("yours", "some-model", null) };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);
        await session.PromptAsync("again", Ct);

        ModelUsageRecorded usage = (await bench.EventsAsync(session.SessionId)).OfType<ModelUsageRecorded>().First();
        Assert.Equal((900L, 40L, (long?)null, (string?)null, (TokenRates?)null), (usage.FreshInput, usage.Output, usage.CostPicos, usage.Currency, usage.Rates));
        UsageDayRow day = Assert.Single(await bench.Reader.ListUsageAsync(session.SessionId, "0001-01-01", "9999-12-31", Ct));
        Assert.Equal((2L, 0L, 2L, 0L, 1_800L), (day.Requests, day.PricedRequests, day.Unpriced, day.CostPicos, day.FreshInput));
    }

    [Fact]
    public async Task Without_a_metered_model_nothing_is_recorded_and_the_events_are_as_they_were()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new TextDelta("Done."), new Usage(10, 2), new Stop(StopReason.EndTurn)]);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<ModelUsageRecorded>());
    }

    [Fact]
    public async Task A_request_beyond_the_spend_limit_is_not_compiled_or_sent_and_the_turn_says_why()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new TextDelta("Done."), new Usage(10, 2), new Stop(StopReason.EndTurn)]);
        bench.Spend = new Refusing("This session has spent $5.00, which reaches its spend limit of $5.00 per session.");
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.SpendLimitReached), (result.Outcome, result.Error));
        Assert.Contains("spend limit of $5.00", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Empty(bench.Model.Requests);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<TurnModelRequested>());
        Assert.Empty(events.OfType<ContextCompiled>());
    }

    private sealed class Refusing(string words) : ISpendGate
    {
        public ValueTask<string?> RefusalAsync(SessionId session, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(words);
    }
}
