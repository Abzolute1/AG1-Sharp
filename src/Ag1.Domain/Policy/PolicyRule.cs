namespace Ag1.Domain.Policy;

/// <summary>
/// A user rule: for one tool, when every predicate holds, the mode table's question becomes permission
/// (design spec §7.6). A rule never applies to what a fixed rule decided.
/// </summary>
/// <param name="Tool">The exact tool name.</param>
/// <param name="Predicates">The conditions, all of which must hold; none means every call of the tool.</param>
public sealed record PolicyRule(string Tool, IReadOnlyList<ArgumentPredicate> Predicates)
{
    /// <summary>Whether the rule covers the action.</summary>
    public bool Matches(ActionFacts facts) =>
        string.Equals(Tool, facts.Tool, StringComparison.Ordinal)
        && Predicates.All(predicate => predicate.IsSatisfiedBy(facts.RuleArguments));

    /// <inheritdoc />
    public bool Equals(PolicyRule? other) =>
        other is not null && string.Equals(Tool, other.Tool, StringComparison.Ordinal) && Predicates.SequenceEqual(other.Predicates);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.Add(Tool, StringComparer.Ordinal);
        foreach (ArgumentPredicate predicate in Predicates)
        {
            hash.Add(predicate);
        }

        return hash.ToHashCode();
    }
}
