namespace Ag1.Domain.Policy;

/// <summary>
/// One <c>policy.set</c> as a whole (design spec P3.5 batch 3, S-P3-28): every part read before anything is
/// written, applied in a fixed order (the mode, the rules removed, the rules added, the entries removed, the entries
/// added, Windows Hello) and written as one batch.
/// </summary>
/// <param name="Mode">The new mode, or null to keep it.</param>
/// <param name="RemoveRules">The rules to take away.</param>
/// <param name="AddRules">The rules to add.</param>
/// <param name="RemoveEgress">The egress entries to take off the list.</param>
/// <param name="AddEgress">The egress entries to put on it.</param>
/// <param name="HelloRequired">Whether Windows Hello is required from now on, or null to keep it (plan revision 92, C36).</param>
public sealed record PolicyChange(
    SessionMode? Mode,
    IReadOnlyList<PolicyRule> RemoveRules,
    IReadOnlyList<PolicyRule> AddRules,
    IReadOnlyList<EgressAllowEntry> RemoveEgress,
    IReadOnlyList<EgressAllowEntry> AddEgress,
    bool? HelloRequired = null)
{
    /// <summary>
    /// The policy after each part that changes it, in order; a part that changes nothing (a rule already there, an
    /// entry not on the list) has no step. No step at all means the change alters nothing.
    /// </summary>
    public IReadOnlyList<PolicyStep> Steps(PolicyDocument before)
    {
        var steps = new List<PolicyStep>();
        PolicyDocument current = before;
        void Take(PolicyStepKind kind, PolicyDocument next, PolicyRule? rule = null, EgressAllowEntry? entry = null)
        {
            if (next.Revision != current.Revision)
            {
                steps.Add(new PolicyStep(kind, next, rule, entry));
                current = next;
            }
        }

        if (Mode is { } mode)
        {
            Take(PolicyStepKind.Mode, current.WithMode(mode));
        }

        foreach (PolicyRule rule in RemoveRules)
        {
            Take(PolicyStepKind.RemoveRule, current.WithoutRule(rule), rule: rule);
        }

        foreach (PolicyRule rule in AddRules)
        {
            Take(PolicyStepKind.AddRule, current.WithRule(rule), rule: rule);
        }

        foreach (EgressAllowEntry entry in RemoveEgress)
        {
            Take(PolicyStepKind.RemoveEgress, current.WithoutEgress(entry), entry: entry);
        }

        foreach (EgressAllowEntry entry in AddEgress)
        {
            Take(PolicyStepKind.AddEgress, current.WithEgress(entry), entry: entry);
        }

        if (HelloRequired is { } hello)
        {
            Take(PolicyStepKind.Hello, current.WithHello(hello));
        }

        return steps;
    }
}
