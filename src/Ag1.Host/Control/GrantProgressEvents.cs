using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Host.Pipes;

namespace Ag1.Host.Control;

/// <summary>
/// Sends how far a workspace grant has come to the connection that asked for it, as <c>workspace.grant.progress</c> events
/// (audit 2026-12-02, C7). A report never waits: the grant's propagation calls it from the system's walk, so each event is
/// queued behind the one before it and sent in order; a connection that is gone simply receives nothing.
/// </summary>
internal sealed class GrantProgressEvents : IProgress<GrantProgress>
{
    private readonly ClientConnection _to;
    private readonly WorkspaceId _workspace;
    private readonly Lock _gate = new();
    private Task _sending = Task.CompletedTask;

    public GrantProgressEvents(ClientConnection to, WorkspaceId workspace)
    {
        _to = to;
        _workspace = workspace;
    }

    /// <inheritdoc />
    public void Report(GrantProgress value)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            _sending = SendAfterAsync(_sending, value);
        }
    }

    /// <summary>Completes once every event reported so far was sent or found unsendable.</summary>
    public Task FlushAsync()
    {
        lock (_gate)
        {
            return _sending;
        }
    }

    private async Task SendAfterAsync(Task before, GrantProgress value)
    {
        await before.ConfigureAwait(false);
        var body = new WorkspaceGrantProgressBody(_workspace, value.Stage, value.Done, value.Total);
        await _to.TrySendAsync(new Envelope(EnvelopeKind.Event, 0, UiMethods.WorkspaceGrantProgress, IpcBody.Encode(body))).ConfigureAwait(false);
    }
}
