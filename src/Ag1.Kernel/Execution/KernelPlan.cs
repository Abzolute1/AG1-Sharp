using System.Text.Json;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Execution;

/// <summary>What a Kernel tool's call makes: the events it settles with, and the result its receipt shows.</summary>
/// <param name="Events">The events, appended in the batch of <c>op.succeeded</c>; none for a call that only reads.</param>
/// <param name="Result">The receipt's data.</param>
internal sealed record KernelPlan(IReadOnlyList<EventPayload> Events, JsonElement Result)
{
    /// <summary>Events appended in the same batch after <c>op.succeeded</c>: a plan's acceptance (plan revision 43, G4).</summary>
    public IReadOnlyList<EventPayload> AfterOutcome { get; init; } = [];

    /// <summary>
    /// When set, the call settles <c>op.failed</c> with it, after <see cref="Events"/> in the same batch: a rejected
    /// completion transaction (plan revision 46, R1). Null for a call that succeeds.
    /// </summary>
    public Ag1.Domain.Errors.ToolException? Failure { get; init; }
}
