using Ag1.Domain.Policy;

namespace Ag1.Contracts.Ipc;

/// <summary>One condition of a user rule.</summary>
public sealed record PolicyPredicateBody(string Argument, PredicateKind Kind, string Value);

/// <summary>A user rule.</summary>
public sealed record PolicyRuleBody(string Tool, IReadOnlyList<PolicyPredicateBody> Predicates);

/// <summary>One entry of the policy's egress list: a public name, or <c>*.</c> and one, on <c>https</c> and port 443.</summary>
public sealed record PolicyEgressBody(string Host, int Port, string Scheme);

/// <summary>The policy in force.</summary>
/// <param name="Mode">The mode.</param>
/// <param name="Rules">The user's rules.</param>
/// <param name="Revision">The policy's revision.</param>
/// <param name="Egress">The egress list; absent when it has no entry.</param>
/// <param name="Voided">In the answer to <c>policy.set</c>: how many waiting approvals the change voided (revision 19, S-P3-24).</param>
/// <param name="HelloRequired">True when Windows Hello is required (plan revision 92, C36); absent when it is not.</param>
/// <param name="Levels">The access levels the Host offers, as the wire spells them, the default first (2026-12-03).</param>
public sealed record PolicyBody(SessionMode Mode, IReadOnlyList<PolicyRuleBody> Rules, string Revision, IReadOnlyList<PolicyEgressBody>? Egress = null, int? Voided = null, bool? HelloRequired = null, IReadOnlyList<string>? Levels = null);

/// <summary><c>policy.set</c>: each part that is given is applied; a part left out changes nothing.</summary>
/// <param name="Mode">The new mode.</param>
/// <param name="Add">Rules to add.</param>
/// <param name="Remove">Rules to remove.</param>
/// <param name="AddEgress">Entries to put on the egress list.</param>
/// <param name="RemoveEgress">Entries to take off it.</param>
/// <param name="HelloRequired">Whether Windows Hello is required from now on (plan revision 92, C36).</param>
public sealed record PolicySetBody(
    string? Mode = null,
    IReadOnlyList<PolicyRuleBody>? Add = null,
    IReadOnlyList<PolicyRuleBody>? Remove = null,
    IReadOnlyList<PolicyEgressBody>? AddEgress = null,
    IReadOnlyList<PolicyEgressBody>? RemoveEgress = null,
    bool? HelloRequired = null);
