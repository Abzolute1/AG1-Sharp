using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Providers.Sse;

namespace Ag1.Providers;

/// <summary>
/// One protocol's mapping of a response's SSE events to neutral events (plan revision 63,
/// design notes C1). It yields at most one <see cref="Error"/>, and once it is
/// <see cref="Ended"/> nothing more is read.
/// </summary>
internal interface IEventMapper
{
    /// <summary>Whether the response is over: it stopped or failed.</summary>
    bool Ended { get; }

    /// <summary>Whether content has begun, which ends the prefill wait.</summary>
    bool Began { get; }

    /// <summary>Events of kinds the mapper does not know, ignored (forward compatibility) and counted.</summary>
    int Ignored { get; }

    /// <summary>The neutral events for <paramref name="sse"/>, added to <paramref name="output"/>.</summary>
    void Map(SseEvent sse, List<ModelEvent> output);

    /// <summary>The stream ended: without the protocol's terminal event that is a truncated response (AC-5.04).</summary>
    void End(List<ModelEvent> output);

    /// <summary>
    /// The response failed with <paramref name="code"/>: one error, and nothing after it. <paramref name="retryAfterMs"/> is
    /// the wait a failed response's <c>Retry-After</c> named, if any; <paramref name="words"/> and <paramref name="requestId"/>
    /// are what the provider said and the id it gave the request, already cleaned by <see cref="ProviderFailure"/> (P3).
    /// </summary>
    void Fail(List<ModelEvent> output, ErrorCode code, int? retryAfterMs = null, string? words = null, string? requestId = null);
}
