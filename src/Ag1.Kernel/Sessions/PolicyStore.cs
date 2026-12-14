using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The one policy document as the journal holds it (design spec §7.6). A change is an event on the policy
/// stream that names the revision it leads to; sessions pick it up when they admit their next turn. Changing
/// the policy is a host-control action: only the Host calls this, for an owner.
/// </summary>
public static class PolicyStore
{
    /// <summary>The policy in force.</summary>
    public static async ValueTask<PolicyDocument> ReadAsync(IJournalReader reader, CancellationToken cancellationToken) =>
        (await PolicyReader.LoadAsync(reader, cancellationToken).ConfigureAwait(false)).Policy;

    /// <summary>Sets the mode. Returns the policy afterwards; nothing is written when the mode is already that.</summary>
    public static ValueTask<PolicyDocument> SetModeAsync(IJournalWriter writer, IJournalReader reader, IIdSource ids, SessionMode mode, CancellationToken cancellationToken) =>
        ChangeAsync(writer, reader, ids, policy => policy.WithMode(mode), after => new PolicyModeChanged(mode, after.Revision), cancellationToken);

    /// <summary>Adds a rule. Nothing is written when the policy already has it.</summary>
    public static ValueTask<PolicyDocument> AddRuleAsync(IJournalWriter writer, IJournalReader reader, IIdSource ids, PolicyRule rule, CancellationToken cancellationToken) =>
        ChangeAsync(writer, reader, ids, policy => policy.WithRule(rule), after => new PolicyRuleAdded(PolicyRuleData.From(rule), after.Revision), cancellationToken);

    /// <summary>Removes a rule. Nothing is written when the policy does not have it.</summary>
    public static ValueTask<PolicyDocument> RemoveRuleAsync(IJournalWriter writer, IJournalReader reader, IIdSource ids, PolicyRule rule, CancellationToken cancellationToken) =>
        ChangeAsync(writer, reader, ids, policy => policy.WithoutRule(rule), after => new PolicyRuleRemoved(PolicyRuleData.From(rule), after.Revision), cancellationToken);

    /// <summary>Puts an origin on the egress list. Nothing is written when the list already has it.</summary>
    public static ValueTask<PolicyDocument> AddEgressAsync(IJournalWriter writer, IJournalReader reader, IIdSource ids, EgressAllowEntry entry, CancellationToken cancellationToken) =>
        ChangeAsync(writer, reader, ids, policy => policy.WithEgress(entry), after => new PolicyEgressAdded(PolicyEgressData.From(entry), after.Revision), cancellationToken);

    /// <summary>Takes an origin off the egress list. Nothing is written when the list does not have it.</summary>
    public static ValueTask<PolicyDocument> RemoveEgressAsync(IJournalWriter writer, IJournalReader reader, IIdSource ids, EgressAllowEntry entry, CancellationToken cancellationToken) =>
        ChangeAsync(writer, reader, ids, policy => policy.WithoutEgress(entry), after => new PolicyEgressRemoved(PolicyEgressData.From(entry), after.Revision), cancellationToken);

    /// <summary>
    /// Gives a journal whose user never chose a mode the default level, <see cref="PolicyDocument.DefaultMode"/> (2026-12-03), as one
    /// journaled <c>policy.mode_changed</c>; a journal with any mode change, the user's choice of locked down among them, is left as
    /// it is. Returns the policy afterwards. The Host calls it once when it opens a journal it can write.
    /// </summary>
    public static async ValueTask<PolicyDocument> EnsureDefaultModeAsync(IJournalWriter writer, IJournalReader reader, IIdSource ids, CancellationToken cancellationToken)
    {
        if (await PolicyReader.ModeChosenAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            return await ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        }

        return await SetModeAsync(writer, reader, ids, PolicyDocument.DefaultMode, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The policy in force and the version of the policy stream it was read at.</summary>
    public static ValueTask<(PolicyDocument Policy, StreamVersion Version)> LoadAsync(IJournalReader reader, CancellationToken cancellationToken) =>
        PolicyReader.LoadAsync(reader, cancellationToken);

    /// <summary>
    /// The events that apply <paramref name="change"/> to <paramref name="before"/>, in order, each naming the
    /// revision it leads to, and the policy after them (P3.5 batch 3, S-P3-28: one batch). None when the change
    /// alters nothing.
    /// </summary>
    public static (PolicyDocument After, IReadOnlyList<EventPayload> Events) Plan(PolicyDocument before, PolicyChange change)
    {
        IReadOnlyList<PolicyStep> steps = change.Steps(before);
        return (steps.Count == 0 ? before : steps[^1].After, [.. steps.Select(Describe)]);
    }

    private static EventPayload Describe(PolicyStep step) => step.Kind switch
    {
        PolicyStepKind.Mode => new PolicyModeChanged(step.After.Mode, step.After.Revision),
        PolicyStepKind.RemoveRule => new PolicyRuleRemoved(PolicyRuleData.From(step.Rule!), step.After.Revision),
        PolicyStepKind.AddRule => new PolicyRuleAdded(PolicyRuleData.From(step.Rule!), step.After.Revision),
        PolicyStepKind.RemoveEgress => new PolicyEgressRemoved(PolicyEgressData.From(step.Entry!), step.After.Revision),
        PolicyStepKind.AddEgress => new PolicyEgressAdded(PolicyEgressData.From(step.Entry!), step.After.Revision),
        PolicyStepKind.Hello => new PolicyHelloChanged(step.After.HelloRequired, step.After.Revision),
        _ => throw new ArgumentOutOfRangeException(nameof(step), step.Kind, "A policy step is a mode, a rule or an egress entry."),
    };

    private static async ValueTask<PolicyDocument> ChangeAsync(
        IJournalWriter writer,
        IJournalReader reader,
        IIdSource ids,
        Func<PolicyDocument, PolicyDocument> change,
        Func<PolicyDocument, EventPayload> describe,
        CancellationToken cancellationToken)
    {
        (PolicyDocument before, StreamVersion version) = await PolicyReader.LoadAsync(reader, cancellationToken).ConfigureAwait(false);
        PolicyDocument after = change(before);
        if (after.Revision == before.Revision)
        {
            return before;
        }

        NewEvent recorded = EventRegistry.CreateEvent(EventId.New(ids), describe(after));
        await writer.AppendAsync(new AppendBatch(StreamId.Policy, version, [recorded]), cancellationToken).ConfigureAwait(false);
        return after;
    }
}
