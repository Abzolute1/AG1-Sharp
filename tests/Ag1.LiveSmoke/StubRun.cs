using Ag1.Contracts.Ipc;

namespace Ag1.LiveSmoke;

/// <summary>What a run of scenario h left for its verdict.</summary>
/// <param name="View">The journal after it.</param>
/// <param name="Stream">The session's stream.</param>
/// <param name="Outcomes">The ledger turn's and each batch turn's result.</param>
/// <param name="Batches">How many batch turns ran.</param>
/// <param name="Sent">Every request of the scenario.</param>
/// <param name="Question">The question turn's result; null when it was not asked.</param>
/// <param name="Asked">The question turn's requests.</param>
/// <param name="Calls">The question turn's tool calls.</param>
/// <param name="CapStop">Why the scenario's cap stopped it, when it did.</param>
internal sealed record StubRun(
    JournalView View,
    string Stream,
    IReadOnlyList<TurnResultBody> Outcomes,
    int Batches,
    IReadOnlyList<Exchange> Sent,
    TurnResultBody? Question,
    IReadOnlyList<Exchange> Asked,
    IReadOnlyList<ConversationCallBody> Calls,
    string? CapStop);
