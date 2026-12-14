using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Testing.Containment;

/// <summary>
/// The container names of one test's Host or containment fixture (2026-12-03): each workspace it grants takes a slot of a
/// <see cref="ContainerPool"/> the first time its stem is asked for, and keeps it until this is disposed, after the workspace's
/// revoke too, so that every question about the workspace, an uninstall's included, has the same answer. A test therefore
/// never starts a container whose name was not used before; see <see cref="ContainerPool"/>.
/// </summary>
public sealed class PooledContainers : IContainerNames, IDisposable
{
    private readonly ContainerPool _pool;
    private readonly Action<string>? _leased;
    private readonly Lock _gate = new();
    private readonly Dictionary<WorkspaceId, ContainerLease> _leases = [];
    private bool _disposed;

    /// <summary>Names from <paramref name="pool"/>; <paramref name="leased"/> is told each stem when it is taken, to clear what a crashed holder left.</summary>
    public PooledContainers(ContainerPool pool, Action<string>? leased = null)
    {
        _pool = pool;
        _leased = leased;
    }

    /// <summary>Names from the shared pool.</summary>
    public static PooledContainers Shared(Action<string>? leased = null) => new(ContainerPool.Shared, leased);

    /// <summary>The stems held now, by workspace.</summary>
    public IReadOnlyDictionary<WorkspaceId, string> Held
    {
        get
        {
            lock (_gate)
            {
                return _leases.ToDictionary(static pair => pair.Key, static pair => pair.Value.Stem);
            }
        }
    }

    /// <inheritdoc />
    /// <exception cref="TimeoutException">No slot of the pool came free in time.</exception>
    public async ValueTask<string> StemOfAsync(WorkspaceId workspaceId, ulong volumeSerial, UInt128 fileId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_leases.TryGetValue(workspaceId, out ContainerLease? held))
            {
                return held.Stem;
            }
        }

        // Waited for outside the lock, so that another workspace of the same test can still be answered.
        ContainerLease lease = await _pool.LeaseAsync(cancellationToken).ConfigureAwait(false);
        string stem = lease.Stem;
        lock (_gate)
        {
            if (_disposed)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(PooledContainers));
            }

            if (!_leases.TryAdd(workspaceId, lease))
            {
                // Another call for the same workspace took a slot first: that one is its stem.
                lease.Dispose();
                return _leases[workspaceId].Stem;
            }
        }

        _leased?.Invoke(stem);
        return stem;
    }

    /// <summary>Gives every slot back.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (ContainerLease lease in _leases.Values)
            {
                lease.Dispose();
            }

            _leases.Clear();
        }
    }
}
