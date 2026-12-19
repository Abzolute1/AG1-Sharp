using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Pipes;

namespace Ag1.Host.Sessions;

/// <summary>
/// The owner connections that watch the Host's events (audit 2026-12-02, P7): an owner joins when it subscribes and leaves when it
/// disconnects. A question a turn asks after every owner of its session left is shown to them.
/// </summary>
internal sealed class OwnerWatchers(Func<SessionEntry[]> loaded)
{
    private readonly Lock _gate = new();
    private readonly List<ClientConnection> _watching = [];

    /// <summary>Adds an owner that has subscribed.</summary>
    private void Add(ClientConnection owner)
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
    private void Remove(ClientConnection connection)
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

    /// <summary>Whether a loaded session has a question open for an owner (plan revision 83, C28).</summary>
    public bool IsAsking(SessionId sessionId) => loaded().Any(entry => entry.Actor.SessionId == sessionId && entry.Presenter.IsAsking);

    /// <summary>The plan or approval the session waits on, with what it is (2026-12-11); null when it is not loaded or asks nothing.</summary>
    public (string Kind, string For)? Asked(SessionId sessionId) => loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId)?.Presenter.Waiting;

    /// <summary>Offers an answer to every loaded session; at most one has that approval open.</summary>
    public bool TryAnswer(ClientConnection from, ApprovalAnswerBody body)
    {
        bool accepted = false;
        foreach (SessionEntry entry in loaded())
        {
            accepted |= entry.Presenter.TryAnswer(from, body);
        }

        return accepted;
    }

    /// <summary>
    /// Lets an owner connection that has just subscribed attend every loaded session whose questions wait for an owner, the last
    /// one having left: a window that restarts is shown them again within the grace period (audit 2026-12-02, P7). It watches the
    /// Host from now on: a question a turn asks after every owner of its session left is shown to it.
    /// </summary>
    public void AdoptOrphaned(ClientConnection owner)
    {
        Add(owner);
        foreach (SessionEntry entry in loaded().Where(static entry => entry.Presenter.IsOrphaned))
        {
            entry.Presenter.Attach(owner);
        }
    }

    /// <summary>Removes a closed connection from every session it attended.</summary>
    public void Detach(ClientConnection connection)
    {
        Remove(connection);
        foreach (SessionEntry entry in loaded())
        {
            entry.Presenter.Detach(connection);
        }
    }
}
