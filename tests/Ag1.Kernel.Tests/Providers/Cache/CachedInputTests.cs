using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Providers.Cache;

/// <summary>
/// AC-5.14's accounting (P5.4 contract 13; plan revision 65, design notes C5): the cached
/// input a provider reports, summed over its usage increments, is journaled with the answer of its request; none leaves
/// the member out, so the event keeps the bytes it had; a report that is not a part of the input is not kept.
/// </summary>
public sealed class CachedInputTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_cached_input_of_the_usage_increments_is_journaled_with_the_answer()
    {
        IReadOnlyList<ModelEvent> answer = [new TextDelta("Done."), new Usage(600, 3, CachedInput: 400), new Usage(600, 2, CachedInput: 600), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        TurnModelResponded responded = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>());
        Assert.Equal((1_200, 5, (int?)1_000), (responded.InputTokens, responded.OutputTokens, responded.CachedInputTokens));
        Assert.Contains("\"cachedInputTokens\":1000,", Encoding.UTF8.GetString(EventRegistry.Encode(responded)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_cached_input_leaves_the_member_out_and_the_event_as_it_was()
    {
        IReadOnlyList<ModelEvent> answer = [new TextDelta("Done."), new Usage(1_200, 5), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        TurnModelResponded responded = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>());
        Assert.Null(responded.CachedInputTokens);
        Assert.DoesNotContain("cachedInputTokens", Encoding.UTF8.GetString(EventRegistry.Encode(responded)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(100, 200)]
    [InlineData(0, 10)]
    [InlineData(100, -5)]
    public async Task A_cached_count_that_is_not_a_part_of_the_input_is_not_kept_and_the_turn_ends_as_it_would(int input, int cached)
    {
        IReadOnlyList<ModelEvent> answer = [new TextDelta("Done."), new Usage(input, 5, cached), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        TurnModelResponded responded = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>());
        Assert.Equal((TurnOutcome.EndTurn, input, (int?)null), (result.Outcome, responded.InputTokens, responded.CachedInputTokens));
    }
}
