using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;

namespace Ag1.Kernel.Tests.Replay;

/// <summary>
/// One P4 conversation (plan revision 56, D2): a reactive script, the surroundings it runs in and how it ends. Its
/// transcript, <c>fixtures/transcripts/p4-&lt;name&gt;.jsonl</c>, is what the script answered in a canonical run, with
/// the digest of each request it was asked.
/// </summary>
/// <param name="Name">The scenario.</param>
/// <param name="Setup">Prepares the bench: files, toolchains, mode and handlers, before the session starts.</param>
/// <param name="Run">Drives the session: its prompts, or a goal.</param>
/// <param name="Steps">What the model answers to each request, from the requests so far.</param>
/// <param name="End">What the session's events must show once it has run.</param>
internal sealed record P4ReplayScenario(
    string Name,
    Func<KernelBench, Task> Setup,
    Func<KernelBench, SessionActor, CancellationToken, Task> Run,
    IReadOnlyList<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>> Steps,
    Action<IReadOnlyList<EventPayload>> End)
{
    /// <summary>The responses the script gives to <paramref name="requests"/>, the requests a run made, in order.</summary>
    public Transcript Answer(IReadOnlyList<ModelRequest> requests) => new(
        seed: 1,
        [.. requests.Select((request, index) => new TranscriptEntry(
            ModelCodec.RequestDigest(request),
            index < Steps.Count ? Steps[index]([.. requests.Take(index + 1)]) : [new Stop(StopReason.EndTurn)]))]);
}
