using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>The <c>policy_egress</c> projection (journal schema 4): one entry of the policy's egress list.</summary>
/// <param name="Key">The entry's host, which is its identity: a name in lower case, or <c>*.</c> and one.</param>
/// <param name="AddedSeq">The sequence number of the event that added it.</param>
public sealed record PolicyEgressRow(string Key, Seq AddedSeq);
