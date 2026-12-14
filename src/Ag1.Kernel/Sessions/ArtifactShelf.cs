using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The session's artifacts and their leases as the Kernel knows them (P4.4 contract 6; plan revision 38, S2): folded
/// from the accepted events of the session's stream. A lease's expiry is the time the journal stamped on its
/// <c>lease.granted</c> plus its minutes, exactly as the journal computes it (D6), so the Kernel and the journal never
/// disagree about which lease has expired.
/// </summary>
internal sealed class ArtifactShelf
{
    private readonly Dictionary<ArtifactId, ArtifactRecorded> _artifacts = [];
    private readonly List<ArtifactId> _order = [];
    private readonly Dictionary<ArtifactId, LeaseRecord> _leases = [];

    /// <summary>Every artifact of the session, newest first.</summary>
    public IEnumerable<ArtifactRecorded> Newest => Enumerable.Range(0, _order.Count).Select(index => _artifacts[_order[_order.Count - 1 - index]]);

    /// <summary>The leases that are active, in no particular order.</summary>
    public IEnumerable<LeaseRecord> ActiveLeases => _leases.Values.Where(static lease => lease.Active);

    public ArtifactRecorded? Artifact(ArtifactId id) => _artifacts.GetValueOrDefault(id);

    /// <summary>The artifact's active lease, or null.</summary>
    public LeaseRecord? ActiveLease(ArtifactId id) => _leases.GetValueOrDefault(id) is { Active: true } lease ? lease : null;

    /// <summary>The active leases that have expired at <paramref name="now"/>: the journal admits no turn while one is active.</summary>
    public IReadOnlyList<LeaseRecord> ExpiredAt(DateTimeOffset now) => [.. ActiveLeases.Where(lease => lease.ExpiresUtc <= now).OrderBy(static lease => lease.ExpiresUtc)];

    /// <summary>Applies one accepted event; <paramref name="occurredUtc"/> is the time the journal stamped on it.</summary>
    public void Apply(EventPayload payload, DateTimeOffset occurredUtc)
    {
        switch (payload)
        {
            case ArtifactRecorded recorded when _artifacts.TryAdd(recorded.ArtifactId, recorded):
                _order.Add(recorded.ArtifactId);
                break;
            case LeaseGranted granted:
                _leases[granted.ArtifactId] = new LeaseRecord(granted.ArtifactId, granted.Minutes, occurredUtc.AddMinutes(granted.Minutes), Active: true);
                break;
            case LeaseReleased released when _leases.TryGetValue(released.ArtifactId, out LeaseRecord? lease):
                _leases[released.ArtifactId] = lease with { Active = false };
                break;
            case VerificationRecorded receipt:
                // A receipt releases the leases it cites in its own event (D11).
                foreach (ArtifactId cited in receipt.ReleasedLeases.Where(_leases.ContainsKey))
                {
                    _leases[cited] = _leases[cited] with { Active = false };
                }

                break;
        }
    }
}
