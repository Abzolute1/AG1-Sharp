using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;

namespace Ag1.Contracts.Events;

// Journal schema 3 (design spec §7.6, P3.4 contract 11): changes of the one policy, on the policy stream.
// Each event names the revision the policy has after it, which the journal recomputes and compares.

/// <summary>One condition of a user rule as it is stored.</summary>
/// <param name="Argument">The argument's name.</param>
/// <param name="Kind">Equality or prefix.</param>
/// <param name="Value">The value to compare with.</param>
public sealed record PolicyPredicateData(string Argument, PredicateKind Kind, string Value);

/// <summary>A user rule as it is stored.</summary>
/// <param name="Tool">The exact tool name.</param>
/// <param name="Predicates">The conditions, all of which must hold.</param>
public sealed record PolicyRuleData(string Tool, IReadOnlyList<PolicyPredicateData> Predicates)
{
    /// <summary>The stored form of a rule.</summary>
    public static PolicyRuleData From(PolicyRule rule) =>
        new(rule.Tool, [.. rule.Predicates.Select(static predicate => new PolicyPredicateData(predicate.Argument, predicate.Kind, predicate.Value))]);

    /// <summary>The rule this stores.</summary>
    public PolicyRule ToRule() =>
        new(Tool, [.. Predicates.Select(static predicate => new ArgumentPredicate(predicate.Argument, predicate.Kind, predicate.Value))]);

    /// <inheritdoc />
    public bool Equals(PolicyRuleData? other) =>
        other is not null && string.Equals(Tool, other.Tool, StringComparison.Ordinal) && Predicates.SequenceEqual(other.Predicates);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(StringComparer.Ordinal.GetHashCode(Tool), Predicates.Count);
}

/// <summary>The user added a rule.</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Revision">The policy's revision after the change.</param>
public sealed record PolicyRuleAdded(PolicyRuleData Rule, PolicyRevision Revision) : EventPayload;

/// <summary>The user removed a rule.</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Revision">The policy's revision after the change.</param>
public sealed record PolicyRuleRemoved(PolicyRuleData Rule, PolicyRevision Revision) : EventPayload;

/// <summary>One entry of the policy's <c>egress</c> list as it is stored (design spec §7.6, destination rule 4).</summary>
/// <param name="Host">A public name in lower case, or <c>*.</c> and one.</param>
/// <param name="Port">Always 443.</param>
/// <param name="Scheme">Always <c>https</c>.</param>
public sealed record PolicyEgressData(string Host, int Port, string Scheme)
{
    /// <summary>The stored form of an entry.</summary>
    public static PolicyEgressData From(EgressAllowEntry entry) => new(entry.Host, EgressAllowEntry.Port, EgressAllowEntry.Scheme);

    /// <summary>The entry this stores.</summary>
    /// <exception cref="MalformedValueException">The host is not one an entry can have, or the port or the scheme is not the only one there is.</exception>
    public EgressAllowEntry ToEntry() =>
        Port == EgressAllowEntry.Port && string.Equals(Scheme, EgressAllowEntry.Scheme, StringComparison.Ordinal)
            ? EgressAllowEntry.Create(Host)
            : throw new MalformedValueException(ErrorCodes.TextMalformed, "An egress entry is https on port 443.");
}

/// <summary>The user put an origin on the egress list.</summary>
/// <param name="Entry">The entry.</param>
/// <param name="Revision">The policy's revision after the change.</param>
public sealed record PolicyEgressAdded(PolicyEgressData Entry, PolicyRevision Revision) : EventPayload;

/// <summary>The user took an origin off the egress list.</summary>
/// <param name="Entry">The entry.</param>
/// <param name="Revision">The policy's revision after the change.</param>
public sealed record PolicyEgressRemoved(PolicyEgressData Entry, PolicyRevision Revision) : EventPayload;

/// <summary>The user chose another mode.</summary>
/// <param name="Mode">The new mode.</param>
/// <param name="Revision">The policy's revision after the change.</param>
public sealed record PolicyModeChanged(SessionMode Mode, PolicyRevision Revision) : EventPayload;

/// <summary>The owner made Windows Hello required, or no longer required (P6.4 contract 6; plan revision 92, C36).</summary>
/// <param name="Required">Whether it is required from now on.</param>
/// <param name="Revision">The policy's revision after the change.</param>
public sealed record PolicyHelloChanged(bool Required, PolicyRevision Revision) : EventPayload;
