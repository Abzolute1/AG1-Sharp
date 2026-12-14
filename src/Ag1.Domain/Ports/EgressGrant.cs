using Ag1.Domain.Ids;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Ports;

/// <summary>What one open egress gate allows (design spec §7.6, "Authority" and destination rule 4).</summary>
/// <param name="SessionId">The session the operation belongs to.</param>
/// <param name="OperationId">The started operation.</param>
/// <param name="Origins">
/// The origins the call may reach, derived from its arguments and shown to the approver, such as
/// <c>https://example.com</c>. A request to any other origin is refused.
/// </param>
/// <param name="Authorized">
/// Whether the user authorised the call's origins: by an approval that showed them, or by the access level they chose
/// (<see cref="AccessLevels.OpensOrigins"/>: Standard's web tools, a site allowed for the session, Full access). Such an
/// origin meets the allow-list rule; otherwise only the policy's <c>egress</c> list does.
/// </param>
/// <param name="Listed">
/// The <c>egress</c> list of the policy the operation's turn runs under (revision 10). Without an authorisation an
/// origin meets rule 4 only when it is on this list and on the list read when the request is judged, so that a
/// removal counts at once and an addition from the next turn.
/// </param>
public sealed record EgressGrant(SessionId SessionId, OperationId OperationId, IReadOnlyList<string> Origins, bool Authorized, IReadOnlyList<EgressAllowEntry> Listed)
{
    /// <summary>Value equality, including the origins and the list element by element.</summary>
    public bool Equals(EgressGrant? other) =>
        other is not null
        && SessionId == other.SessionId
        && OperationId == other.OperationId
        && Authorized == other.Authorized
        && Origins.SequenceEqual(other.Origins, StringComparer.Ordinal)
        && Listed.SequenceEqual(other.Listed);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(SessionId, OperationId, Authorized, Origins.Count, Listed.Count);

    /// <summary>Whether the turn's list has an entry for <paramref name="host"/>.</summary>
    public bool Lists(string host) => Listed.Any(entry => entry.Matches(host));
}
