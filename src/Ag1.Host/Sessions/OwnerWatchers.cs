using Ag1.Host.Pipes;

namespace Ag1.Host.Sessions;

/// <summary>
/// The owner connections that watch the Host's events (audit 2026-12-02, P7): an owner joins when it subscribes and leaves when it
/// disconnects. A question a turn asks after every owner of its session left is shown to them.
/// </summary>
internal sealed class OwnerWatchers
{
    private readonly Lock _gate = new();
    private readonly List<ClientConnection> _watching = [];

    /// <summary>Adds an owner that has subscribed.</summary>
    public void Add(ClientConnection owner)
    {
        lock (_gate)
        {
            if (!_watching.Contains(owner))
            {
                _watching.Add(owner);
            }
        }
    }

    /// <summary>Removes a connection that has closed.</summary>
    public void Remove(ClientConnection connection)
    {
        lock (_gate)
        {
            _watching.Remove(connection);
        }
    }

    /// <summary>The owners that watch now.</summary>
    public IReadOnlyList<ClientConnection> Now()
    {
        lock (_gate)
        {
            return [.. _watching.Where(static watcher => !watcher.IsClosing)];
        }
    }
}
