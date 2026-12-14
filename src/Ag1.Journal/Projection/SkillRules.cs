using Ag1.Contracts.Events;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The skills' events (journal schema 16, skills of 2026-12-10). They change no table: the journal checks that each names a skill as the
/// format names one, with a trigger it knows, and that a read's load belongs to one of the session's operations that is running.
/// </summary>
internal static class SkillRules
{
    /// <summary>Checks <paramref name="payload"/>, a skill event of <paramref name="session"/>.</summary>
    public static void Apply(EventPayload payload, SessionRow session, JournalTables tables)
    {
        if (payload is SkillSuggested suggested)
        {
            if (suggested.Names is not { Count: > 0 and <= 2 } || !suggested.Names.All(IsName) || suggested.Names.Distinct(StringComparer.Ordinal).Count() != suggested.Names.Count)
            {
                throw Reject.InvalidPayload("A suggestion names one or two skills, each once, as the format names one.");
            }

            return;
        }

        if (payload is not SkillLoaded loaded)
        {
            return;
        }

        if (!IsName(loaded.Name) || !SkillTriggers.IsKnown(loaded.Trigger) || loaded.Bytes < 0 || loaded.File is { Length: 0 or > 1024 })
        {
            throw Reject.InvalidPayload("A skill's load names the skill, one of the triggers owner, harness and model, and what it gave.");
        }

        if ((loaded.OperationId is null) != string.Equals(loaded.Trigger, SkillTriggers.Owner, StringComparison.Ordinal))
        {
            throw Reject.InvalidPayload("A skill the owner invoked names no operation; one the model read names the read.");
        }

        if (loaded.OperationId is { } read && OperationRules.Load(read, session, tables).State != OperationState.Started)
        {
            throw Reject.Precondition($"Operation {read} is not running, so it read no skill.");
        }
    }

    /// <summary>A skill's name as the Agent Skills format names one: 1 to 64 of a-z, 0-9 and -, no hyphen at an end or two together.</summary>
    private static bool IsName(string name) =>
        name.Length is > 0 and <= 64 && name.All(static one => one is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
        && name[0] != '-' && name[^1] != '-' && !name.Contains("--", StringComparison.Ordinal);
}
