using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// A child's model in a parallel step (parallel subagents of 2026-12-03): its request is sent while the child holds the baton, so
/// requests leave in the ring's order, and the baton is let go while the answer comes. The answer is read whole before the child
/// takes the baton back; a child streams to nobody, so nothing is shown later than it would have been.
/// </summary>
internal sealed class TakingTurnsModel(IModelProvider<ModelRequest, ModelEvent> inner) : IModelProvider<ModelRequest, ModelEvent>
{
    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (TurnTaking.Current is not { Holding: true } seat)
        {
            await foreach (ModelEvent one in inner.StreamAsync(request, profile, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return one;
            }

            yield break;
        }

        // Called now, so that what the provider does before its first wait (taking the request in) happens under the baton.
        Task<List<ModelEvent>> answer = ReadAsync(inner.StreamAsync(request, profile, cancellationToken), cancellationToken);
        foreach (ModelEvent one in await seat.AwaitAsync(answer).ConfigureAwait(false))
        {
            yield return one;
        }
    }

    private static async Task<List<ModelEvent>> ReadAsync(IAsyncEnumerable<ModelEvent> stream, CancellationToken cancellationToken)
    {
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in stream.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            events.Add(one);
        }

        return events;
    }
}
