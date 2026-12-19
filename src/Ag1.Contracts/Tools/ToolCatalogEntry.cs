using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Contracts.Tools;

/// <summary>
/// One tool as data (design spec §7.6). What a tool may do is read from these fields and never from its name
/// or its arguments' text.
/// </summary>
/// <param name="Name">The name the model calls it by.</param>
/// <param name="Description">What the model is told about it.</param>
/// <param name="InputSchema">The JSON Schema of its arguments.</param>
/// <param name="Effect">What it can do; drives policy and tier.</param>
/// <param name="MinTier">The lowest tier able to run it.</param>
/// <param name="MutatesWorkspace">Whether success bumps the session's workspace mutation counter.</param>
/// <param name="DurableState">The scope of persistent state it can change.</param>
/// <param name="Egress">Whether its arguments can carry data off the machine.</param>
/// <param name="ResultBudgetBytes">The most bytes of its result the model is shown.</param>
/// <param name="TimeoutMsDefault">How long it may run when the call does not say.</param>
/// <param name="TimeoutMsMax">The longest a call may ask for.</param>
/// <param name="Phases">The goal phases in which it is offered.</param>
/// <param name="RuleArguments">
/// The top-level scalar arguments a user rule may test. Free text that would make a rule a judgement about
/// content — a command line, file content — is never listed.
/// </param>
public sealed record ToolCatalogEntry(
    string Name,
    string Description,
    JsonElement InputSchema,
    ToolEffect Effect,
    ContainmentTier MinTier,
    bool MutatesWorkspace,
    DurableState DurableState,
    bool Egress,
    int ResultBudgetBytes,
    int TimeoutMsDefault,
    int TimeoutMsMax,
    IReadOnlyList<GoalPhase> Phases,
    IReadOnlyList<string> RuleArguments)
{
    /// <summary>Optional shorter wording for a constrained model. It changes neither the schema nor authorization.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? CompactDescription { get; init; }

    /// <summary>The part of the entry the model sees.</summary>
    public ToolDefinition ToDefinition() => new(Name, Description, InputSchema);
}
