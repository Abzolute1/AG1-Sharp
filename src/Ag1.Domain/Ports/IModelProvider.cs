using Ag1.Domain.Providers;

namespace Ag1.Domain.Ports;

/// <summary>
/// A model: one request in, a stream of events out. The request and event types are the provider-neutral model
/// contract, which lives with the other serialisation contracts; the domain names the port without knowing
/// their shape.
/// </summary>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TEvent">The stream event type.</typeparam>
public interface IModelProvider<in TRequest, out TEvent>
{
    /// <summary>
    /// Sends one request to the model <paramref name="profile"/> names and streams the answer (P5.4 contract 1). A stream
    /// that ends without a stop event is an error of the provider.
    /// </summary>
    IAsyncEnumerable<TEvent> StreamAsync(TRequest request, ProviderProfile profile, CancellationToken cancellationToken);
}
