namespace Ag1.LiveSmoke;

/// <summary>What the gate is doing while a turn runs: the label every request of that turn is recorded under, and what it does to them.</summary>
/// <param name="Scenario">The scenario, such as <c>b</c>.</param>
/// <param name="Conversation">The conversation the turn belongs to; requests of one conversation are compared for their prefix.</param>
/// <param name="InvalidMaxTokens">Whether each request's <c>max_tokens</c> is made -1, which the API refuses before generating (scenario e).</param>
/// <param name="OnFirstToken">Called when the first content delta of a response arrives (scenario f cancels there).</param>
/// <param name="Cap">The scenario's own cap, in an extended run; null for none.</param>
/// <param name="Probes">Names and texts the gate looks for in each body's strings (<see cref="BodyProbe"/>); null for none.</param>
internal sealed record GateStage(string Scenario, string Conversation, bool InvalidMaxTokens = false, Action? OnFirstToken = null, ScenarioCap? Cap = null, IReadOnlyList<KeyValuePair<string, string>>? Probes = null)
{
    /// <summary>The stage outside any scenario: a request then is a fault of the gate, and is refused.</summary>
    public static GateStage Idle { get; } = new("-", "-");
}
