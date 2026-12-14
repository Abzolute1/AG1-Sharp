using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Support;

/// <summary>A model whose first answer never comes: it waits until the request is cancelled. Later requests go to <paramref name="inner"/>.</summary>
internal sealed class HangingModel(IModelProvider<ModelRequest, ModelEvent> inner, TaskCompletionSource started) : IModelProvider<ModelRequest, ModelEvent>
{
    private int _requests;

    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken) =>
        Interlocked.Increment(ref _requests) == 1 ? HangAsync(cancellationToken) : inner.StreamAsync(request, profile, cancellationToken);

    private async IAsyncEnumerable<ModelEvent> HangAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        started.TrySetResult();
        await Waiting.UntilCancelledAsync(cancellationToken);
        yield break;
    }
}
