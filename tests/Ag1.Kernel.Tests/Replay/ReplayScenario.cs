using Ag1.Contracts.Model;
using Ag1.Domain.Policy;

namespace Ag1.Kernel.Tests.Replay;

/// <summary>One recorded conversation and the surroundings it is replayed in.</summary>
/// <param name="Name">The scenario; its transcript is <c>fixtures/transcripts/p3-&lt;name&gt;.jsonl</c>.</param>
/// <param name="Mode">The mode of the session.</param>
/// <param name="Files">The files of the workspace when the session starts.</param>
/// <param name="Approvals">The answer to each approval that is asked for, in order: true approves.</param>
/// <param name="Prompts">The user's messages, one turn each.</param>
/// <param name="Responses">What the model answers to each request, in order.</param>
internal sealed record ReplayScenario(
    string Name,
    SessionMode Mode,
    IReadOnlyDictionary<string, string> Files,
    IReadOnlyList<bool> Approvals,
    IReadOnlyList<string> Prompts,
    IReadOnlyList<IReadOnlyList<ModelEvent>> Responses)
{
    /// <summary>The transcript of the scenario in format v1.</summary>
    public string Transcript => new Transcript(seed: 1, [.. Responses.Select(static events => new TranscriptEntry(null, events))]).Format();
}
