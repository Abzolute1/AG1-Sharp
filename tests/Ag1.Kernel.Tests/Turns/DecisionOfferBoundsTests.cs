using System.Runtime.CompilerServices;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The decision card's request is cheap and bounded (2026-12-11): it is sent with the options' own effort for it, not the session's; past the
/// options' limit it is cancelled, no card is made, the answer stands and the turn ends; and the time it took is recorded with the offer.
/// </summary>
public sealed class DecisionOfferBoundsTests
{
    private const string Asking = "The update fixes the crash on start, but it restarts the service.\n\nShall I install it now, or wait for 2.1?";
    private const string Valid = "{\"question\":\"Install the update now?\",\"explanation\":\"Install now restarts the service. Waiting keeps the crash until 2.1.\",\"choices\":[\"Install now\",\"Wait for 2.1\"]}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_request_is_sent_with_the_offers_effort_and_the_turns_with_the_sessions()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say(Asking), ModelScript.Call(("o1", DecisionOffer.ToolName, Valid)));
        bench.Options = bench.Options with { OffersDecisions = true, Effort = ModelEffort.High, OfferEffort = ModelEffort.Minimal };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Is there an update?", Ct);

        Assert.Equal([ModelEffort.High, ModelEffort.Minimal], bench.Model.Requests.Select(static request => request.Effort));
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<OfferMade>());
        Assert.Equal((ModelEffort.Low, TimeSpan.FromSeconds(8)), (new KernelOptions(new byte[32]).OfferEffort, new KernelOptions(new byte[32]).OfferLimit));
    }

    [Fact]
    public async Task A_model_slower_than_the_limit_gives_no_card_and_the_turn_ends_soon_after_the_limit()
    {
        var model = new SilentAfterFirst(Asking);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Time = TimeProvider.System;
        bench.Options = bench.Options with { OffersDecisions = true, OfferLimit = TimeSpan.FromMilliseconds(300) };
        SessionActor session = await bench.StartSessionAsync();

        long started = TimeProvider.System.GetTimestamp();
        TurnResult result = await session.PromptAsync("Is there an update?", Ct);
        TimeSpan took = TimeProvider.System.GetElapsedTime(started);

        // The second request was asked and never answered: the limit cancelled it, and the turn ended as the model left it.
        Assert.Equal(2, model.Requests);
        Assert.Equal((TurnOutcome.EndTurn, Asking), (result.Outcome, result.FinalText));
        Assert.True(took < TimeSpan.FromMilliseconds(300) + TimeSpan.FromSeconds(5), $"the turn took {took} with a limit of 300 ms");
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OfferMade>());
        Assert.Single(events.OfType<TurnEnded>());
        Assert.Null(session.Record.Offers.Open);
    }

    [Fact]
    public async Task The_time_the_request_took_is_recorded_with_the_offer()
    {
        KernelBench? bench = null;
        var model = new ReactiveModel(
            _ => ModelScript.Say(Asking),
            _ =>
            {
                bench!.Journal.Clock.Advance(TimeSpan.FromMilliseconds(1_234));
                return ModelScript.Call(("o1", DecisionOffer.ToolName, Valid));
            });
        bench = await KernelBench.CreateAsync();
        await using KernelBench owned = bench;
        bench.ModelOverride = model;
        bench.Options = bench.Options with { OffersDecisions = true };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Is there an update?", Ct);

        Assert.Equal(1_234L, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<OfferMade>()).ElapsedMs);
    }

    /// <summary>A model that answers the turn's request with <paramref name="answer"/> and then never answers again until it is cancelled.</summary>
    private sealed class SilentAfterFirst(string answer) : IModelProvider<ModelRequest, ModelEvent>
    {
        private int _requests;

        /// <summary>How many requests were made.</summary>
        public int Requests => Volatile.Read(ref _requests);

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _requests) == 1)
            {
                foreach (ModelEvent one in ModelScript.Say(answer))
                {
                    yield return one;
                }

                yield break;
            }

            // Never answers: only a cancellation ends the wait.
            await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            yield break;
        }
    }
}
