using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>The outcome of one compile.</summary>
/// <param name="Projection">Region 2 of the request: the conversation, each message as written or at its rung.</param>
/// <param name="Reductions">The ledger entries this compile adds; they are journaled before the request is sent.</param>
/// <param name="Markers">The markers that stand in the projection, in the order they stand.</param>
/// <param name="Stats">What the compile did.</param>
internal sealed record CompileResult(
    IReadOnlyList<ModelMessage> Projection,
    IReadOnlyList<LedgerEntry> Reductions,
    IReadOnlyList<Marker> Markers,
    CompileStats Stats)
{
    /// <summary>
    /// For each message of <see cref="Projection"/>, the position of the message of the branch it is, or the one a marker stands
    /// before: what a summary request cuts the projection by (audit 2026-12-02, V14).
    /// </summary>
    public IReadOnlyList<long> Positions { get; init; } = [];

    /// <summary>The message of the skills kept in view after a marker, when <see cref="Projection"/> holds one: worded by this compile, no message or marker of the session.</summary>
    public UserMessage? SkillsKept { get; init; }
}
