using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A model for the compaction tests (plan revision 48): a request that offers <c>submit_summary</c> alone is a summary
/// request, answered by <paramref name="summarise"/> with how many summary requests came before; every other request is
/// answered by the next of <paramref name="steps"/>, and an end of turn once they run out.
/// </summary>
internal sealed class CompactingModel(Func<ModelRequest, int, IReadOnlyList<ModelEvent>> summarise, params Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] steps) : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly List<ModelRequest> _requests = [];
    private readonly List<ModelRequest> _summaries = [];

    /// <summary>Every request that was not a summary request, in order.</summary>
    public IReadOnlyList<ModelRequest> Requests => _requests;

    /// <summary>Every summary request, in order.</summary>
    public IReadOnlyList<ModelRequest> Summaries => _summaries;

    /// <summary>The profile each summary request was sent with, in order (plan revision 61, C1).</summary>
    public List<ProviderProfile> SummaryProfiles { get; } = [];

    /// <summary>Whether <paramref name="request"/> asks for a summary: it offers <c>submit_summary</c> and nothing else.</summary>
    public static bool IsSummaryRequest(ModelRequest request) => request.Tools is [{ Name: "submit_summary" }];

    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IReadOnlyList<ModelEvent> events;
        if (IsSummaryRequest(request))
        {
            _summaries.Add(request);
            SummaryProfiles.Add(profile);
            events = summarise(request, _summaries.Count - 1);
        }
        else
        {
            _requests.Add(request);
            events = _requests.Count <= steps.Length ? steps[_requests.Count - 1](_requests) : [new Stop(StopReason.EndTurn)];
        }

        foreach (ModelEvent modelEvent in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return modelEvent;
        }

        await Task.CompletedTask;
    }
}
