using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Tools.Schema;

namespace Ag1.Tools.Catalog;

/// <summary>
/// What a catalog entry must satisfy before a tool can be registered (design spec §7.6, AC-3.11). Policy and
/// tier are derived from these fields, so an entry that leaves one unset or states a combination that cannot be
/// true is refused instead of being given a default.
/// </summary>
internal static class CatalogRules
{
    public static void Require(ToolCatalogEntry entry, JsonSchema schema)
    {
        Require(IsName(entry.Name), entry, "the name is lower-case letters, digits and underscores, starting with a letter");
        Require(!string.IsNullOrWhiteSpace(entry.Description), entry, "it has no description");
        Require(entry.Effect != ToolEffect.None && Enum.IsDefined(entry.Effect), entry, "it declares no effect");
        Require(entry.MinTier != ContainmentTier.None && Enum.IsDefined(entry.MinTier), entry, "it names no lowest tier");
        Require(Enum.IsDefined(entry.DurableState), entry, "its durable state is not one of the four scopes");
        Require(entry.ResultBudgetBytes > 0, entry, "its result budget is not positive");
        Require(entry.TimeoutMsDefault > 0 && entry.TimeoutMsDefault <= entry.TimeoutMsMax, entry, "its default time limit is not between 1 ms and its maximum");
        Require(entry.Phases.Count > 0 && entry.Phases.All(static phase => phase != GoalPhase.None && Enum.IsDefined(phase)), entry, "it is offered in no goal phase");
        Require(entry.RuleArguments.All(schema.PropertyNames.Contains), entry, "a rule argument is not one of its arguments");
        RequireConsistent(entry);
    }

    private static void RequireConsistent(ToolCatalogEntry entry)
    {
        bool readOnly = entry.Effect is ToolEffect.Read or ToolEffect.StateOnly;
        Require(!readOnly || !entry.MutatesWorkspace, entry, "a tool that only reads cannot mutate the workspace");
        Require(entry.Effect != ToolEffect.WriteWorkspace || (entry.MutatesWorkspace && entry.MinTier >= ContainmentTier.Write), entry, "a tool that writes the workspace mutates it and needs a tier that can write");
        Require(entry.Effect != ToolEffect.HostControl || entry.MinTier == ContainmentTier.HostControl, entry, "a host-control tool runs in the host-control tier");
        Require(entry.Effect != ToolEffect.Network || entry.Egress, entry, "a network tool has an egress path");
        Require(entry.MinTier != ContainmentTier.WriteNet || entry.Egress, entry, "a tool in the network tier has an egress path");
    }

    private static bool IsName(string name) =>
        name.Length is > 0 and <= 64 && name[0] is >= 'a' and <= 'z' && name.All(static c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_');

    private static void Require(bool condition, ToolCatalogEntry entry, string problem)
    {
        if (!condition)
        {
            throw new ToolException(ErrorCodes.ToolCatalogInvalid, $"The tool '{entry.Name}' cannot be registered: {problem}.");
        }
    }
}
