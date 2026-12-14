using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>The <c>policy_rules</c> projection (journal schema 3): one user rule.</summary>
/// <param name="Key">The rule in its one text form, which is also its identity.</param>
/// <param name="AddedSeq">The sequence number of the event that added it.</param>
public sealed record PolicyRuleRow(string Key, Seq AddedSeq);
