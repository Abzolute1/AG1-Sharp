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
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Context.CompactionTests;

namespace Ag1.Kernel.Tests.Providers.Cost;

/// <summary>Requests outside the conversation still consume the owner's spend allowance.</summary>
public sealed class CompactionUsageTests
{
    private static readonly ModelPrice Price = new("USD", [new PricePeriod(null, null, new TokenRates(1, 2, 1, 1, 1))]);
    private static readonly MeteredModel Paid = new("provider", "paid", Price);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stream_ending_without_a_stop_keeps_its_reported_usage_once()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            [new Usage(53, 0), new TextDelta("An incomplete answer"), new Usage(0, 4)]);
        bench.Options = bench.Options with { Metered = Paid };
        SessionActor session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderStreamIncomplete), (result.Outcome, result.Error));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ModelUsageRecorded interrupted = Assert.Single(events.OfType<ModelUsageRecorded>());
        Assert.Equal(ModelUsageSource.Interrupted, interrupted.Source);
        Assert.Equal(61L, interrupted.CostPicos);
        Assert.Empty(events.OfType<TurnModelResponded>());
    }

    [Fact]
    public async Task A_malformed_summary_still_reaches_the_limit_when_the_provider_reported_its_tokens()
    {
        var model = new CompactingModel((_, _) => [new Usage(10_000, 2)],
            [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Never.")]);
        await using KernelBench bench = await BenchAsync(model);
        bench.Options = bench.Options with { Metered = Paid };
        bench.Spend = new AfterCharge(bench);
        SessionActor session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("Read the files.", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.SpendLimitReached), (result.Outcome, result.Error));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ModelUsageRecorded summary = Assert.Single(events.OfType<ModelUsageRecorded>(), static item => item.Source == ModelUsageSource.Summary);
        Assert.Equal(10_004L, summary.CostPicos);
    }

    [Fact]
    public async Task Rejected_and_accepted_summaries_are_both_counted_without_adding_conversation_turns()
    {
        CompactingModel model = Model(rejectFirst: true);
        await using KernelBench bench = await BenchAsync(model);
        bench.Options = bench.Options with { Metered = Paid };
        var observer = new RecordingObserver();
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read the files.", Ct);

        Assert.True(model.Summaries.Count >= 2);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(model.Requests.Count, events.OfType<TurnModelResponded>().Count());
        ModelUsageRecorded[] recorded = [.. events.OfType<ModelUsageRecorded>()];
        Assert.Equal(model.Requests.Count + model.Summaries.Count, recorded.Length);
        Assert.Equal(model.Summaries.Count, recorded.Count(static usage => usage.Source == ModelUsageSource.Summary && usage.FreshInput == 10_000));
        Assert.Equal(recorded, observer.Charges.ToArray());
        UsageDayRow day = Assert.Single(await bench.Reader.ListUsageAsync(session.SessionId, "0001-01-01", "9999-12-31", Ct));
        Assert.Equal(recorded.Length, day.PricedRequests);
        Assert.Equal(recorded.Sum(static usage => usage.FreshInput + (2 * usage.Output)), day.CostPicos);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_summary_reaching_the_limit_holds_back_the_next_request_including_a_summary_retry(bool rejectFirst)
    {
        CompactingModel model = Model(rejectFirst);
        await using KernelBench bench = await BenchAsync(model);
        bench.Options = bench.Options with { Metered = Paid };
        bench.Spend = new AfterCharge(bench);
        SessionActor session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("Read the files.", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.SpendLimitReached), (result.Outcome, result.Error));
        Assert.Single(model.Summaries);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ModelUsageRecorded charge = Assert.Single(events.OfType<ModelUsageRecorded>(), static usage => usage.FreshInput == 10_000);
        Assert.Equal(model.Requests.Count + 1, charge.Request);
        Assert.Equal(model.Requests.Count, events.OfType<TurnModelRequested>().Count());
    }

    [Fact]
    public async Task A_transient_failure_that_reported_usage_cannot_retry_beyond_the_limit()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            [new Usage(10_000, 2), new Error(ErrorClass.Transient, "AG1-PRV-017")], ModelScript.Say("Never."));
        bench.Options = bench.Options with { Metered = Paid };
        bench.Spend = new AfterCharge(bench);
        bench.Time = TimeProvider.System;
        SessionActor session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.SpendLimitReached), (result.Outcome, result.Error));
        Assert.Single(bench.Model.Requests);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ModelUsageRecorded interrupted = Assert.Single(events.OfType<ModelUsageRecorded>());
        Assert.Equal(ModelUsageSource.Interrupted, interrupted.Source);
        Assert.Equal(10_004L, interrupted.CostPicos);
        Assert.Empty(events.OfType<TurnModelResponded>());
    }

    [Fact]
    public void The_parallel_allowance_accounts_for_long_context_cache_prices_and_overflow()
    {
        var options = new KernelOptions(new byte[32]) { Context = new Kernel.Context.Compiler.CompilerOptions(16_384), MaxOutputTokens = 4_096 };
        Assert.Equal(0, RequestAllowance.Ceiling(options));
        Assert.Equal(0, RequestAllowance.Ceiling(options with { Metered = Paid with { Price = ModelPrice.Nothing } }));
        var price = new ModelPrice("USD", [new PricePeriod(null, null, new TokenRates(3, 7, 9),
            new PriceTier(8_192, new TokenRates(4, 10, CacheWriteLong: 21)), new OffPeakRule(new TokenRates(2, 3), [], false))]);
        Assert.Equal((16_384L * 21) + (4_096L * 10), RequestAllowance.Ceiling(options with { Metered = Paid with { Price = price } }));
        var enormous = new ModelPrice("USD", [new PricePeriod(null, null, new TokenRates(long.MaxValue, long.MaxValue))]);
        Assert.Equal(long.MaxValue, RequestAllowance.Ceiling(options with { Metered = Paid with { Price = enormous } }));
    }

    [Fact]
    public async Task Every_paid_call_holds_a_slot_until_its_charge_is_reported_even_on_a_summary_retry()
    {
        CompactingModel model = Model(rejectFirst: true);
        await using KernelBench bench = await BenchAsync(model);
        bench.Options = bench.Options with { Metered = Paid };
        var gate = new RecordingGate();
        var observer = new RecordingObserver { UsageReported = () => gate.ChargedWhileHeld.Add(gate.Active) };
        bench.Spend = gate;
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read the files.", Ct);

        Assert.True(model.Summaries.Count >= 2);
        Assert.Equal(model.Requests.Count + model.Summaries.Count, gate.ChargedWhileHeld.Count);
        Assert.Equal(gate.Ceilings.Count, gate.ChargedWhileHeld.Count);
        Assert.All(gate.ChargedWhileHeld, static held => Assert.Equal(1, held));
        Assert.All(gate.Ceilings, held => Assert.Equal(RequestAllowance.Ceiling(bench.Options), held));
        Assert.Equal(0, gate.Active);
    }

    [Fact]
    public async Task A_failed_attempt_releases_its_slot_and_a_retry_gets_a_new_one()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            [new Usage(22, 1), new Error(ErrorClass.Transient, "AG1-PRV-017")], ModelScript.Say("Done."));
        bench.Options = bench.Options with { Metered = Paid };
        var gate = new RecordingGate();
        bench.Spend = gate;
        bench.Time = TimeProvider.System;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("go", Ct);

        Assert.Equal(2, gate.Ceilings.Count);
        Assert.Equal(0, gate.Active);
        ModelUsageRecorded[] calls = [.. (await bench.EventsAsync(session.SessionId)).OfType<ModelUsageRecorded>()];
        Assert.Equal([ModelUsageSource.Interrupted, ModelUsageSource.Answer], calls.Select(static usage => usage.Source));
        Assert.Equal(144L, calls.Sum(static call => call.CostPicos));
    }

    private sealed class RecordingGate : ISpendCoordinator
    {
        public List<long> Ceilings { get; } = [];

        public List<int> ChargedWhileHeld { get; } = [];

        public int Active { get; private set; }

        public ValueTask<string?> RefusalAsync(SessionId session, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);

        public async ValueTask<IDisposable?> AdmitAsync(SessionId session, long ceilingPicos, Func<Task, CancellationToken, Task>? waitForRoom, CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            Ceilings.Add(ceilingPicos);
            Active++;
            return new Slot(this);
        }

        private sealed class Slot(RecordingGate gate) : IDisposable
        {
            public void Dispose() => gate.Active--;
        }
    }

    private static CompactingModel Model(bool rejectFirst) =>
        new((_, attempt) => [.. (rejectFirst && attempt == 0 ? ModelScript.Say("No summary.") : Summary("Read the files."))
            .Select(static item => item is Usage ? new Usage(10_000, 10) : item)],
            [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);

    private sealed class AfterCharge(KernelBench bench) : ISpendGate
    {
        public async ValueTask<string?> RefusalAsync(SessionId session, CancellationToken cancellationToken)
        {
            IReadOnlyList<UsageDayRow> rows = await bench.Reader.ListUsageAsync(session, "0001-01-01", "9999-12-31", cancellationToken);
            return rows.Sum(static row => row.CostPicos) >= 10_000 ? "Reached the test spend limit." : null;
        }
    }
}
