using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The live harness state of a request on a wire that keeps every state where it was sent (<see cref="TailText.InPlace"/>): there it is
/// written as what changed since the state the projection shows last, about twenty tokens, and whole only when it is the first state the
/// request shows or the last whole one stands more than <see cref="TailText.LocalWholeAfter"/> back. The fixed cost <c>F</c> is then the
/// head and the live state as written, which the compile settles from the projection it leaves (2026-12-11): counted whole, the live
/// state took some 1,600 to 2,200 tokens of room from the history that the wire never sends.
/// </summary>
/// <param name="Tail">The live state, whole.</param>
/// <param name="HeadUnits">The UTF-16 units of the head: the system prompt, the tool definitions and the project's instructions.</param>
internal sealed record LiveState(TailMessage Tail, int HeadUnits)
{
    /// <summary>The fixed cost with the live state written in <paramref name="units"/> units.</summary>
    public int FixedTokens(ContextBudget budget, int units) => budget.EstimateTokens(HeadUnits + units);
}
