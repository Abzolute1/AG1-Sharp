using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>Coordinates session creation, selection and close operations on the current Host connection.</summary>
internal sealed class ShellSessions(ShellViewModel shell, ShellLink link, IUiDispatcher ui, Action<IReadOnlyList<SessionItem>> replace, Action<string?> noticeChanged)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<string?>> _opening = new(StringComparer.Ordinal);

    // A double-click on New Chat while the first call is in flight should only create one chat.
    public Task<string?> NewSessionAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string folder = workspaceId ?? string.Empty;
        lock (_gate)
        {
            foreach (string completed in _opening.Where(static pair => pair.Value.IsCompleted).Select(static pair => pair.Key).ToList())
            {
                _opening.Remove(completed);
            }

            if (_opening.TryGetValue(folder, out Task<string?>? pending))
            {
                return pending.WaitAsync(cancellationToken);
            }

            return _opening[folder] = StartAsync(workspaceId, cancellationToken);
        }
    }

    private void Say(HostConnection connection, string? notice)
    {
        if (ReferenceEquals(connection, link.Connection))
        {
            noticeChanged(notice);
        }
    }

    /// <summary>
    /// The workspaces the Host has granted, read when a new session is asked for (C16): a new session needs one, and
    /// only an owner can grant one.
    /// </summary>
    public async Task<IReadOnlyList<WorkspaceItem>> WorkspacesAsync(CancellationToken cancellationToken)
    {
        if (link.Connection is not { } connection)
        {
            return [];
        }

        (IReadOnlyList<WorkspaceItem> workspaces, string? notice) = await SessionStarts.WorkspacesAsync(connection, cancellationToken).ConfigureAwait(false);
        ui.Post(() => Say(connection, notice));
        return workspaces;
    }

    /// <summary>
    /// Starts a session in <paramref name="workspaceId"/>, or a chat with no folder when null, and selects it once the Host lists it (C16);
    /// when one there has no message yet, that one is opened again instead (<see cref="BlankSessions"/>). Its id, or null when refused.
    /// </summary>
    private async Task<string?> StartAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        if (BlankSessions.Reusable(shell.Sessions, workspaceId, shell.SelectedSession?.SessionId) is { } blank)
        {
            ui.Post(() =>
            {
                shell.SelectedSession = blank;
                noticeChanged(null);
            });
            return blank.SessionId;
        }

        if (link.Connection is not { } connection)
        {
            return null;
        }

        (string? id, IReadOnlyList<SessionItem> sessions, string? notice) = await SessionStarts.CreateAsync(connection, workspaceId, cancellationToken).ConfigureAwait(false);
        ui.Post(() =>
        {
            if (!ReferenceEquals(connection, link.Connection))
            {
                return;
            }

            if (id is not null)
            {
                replace(sessions);
                shell.SelectedSession = shell.Sessions.FirstOrDefault(session => string.Equals(session.SessionId, id, StringComparison.Ordinal)) ?? shell.SelectedSession;
            }

            noticeChanged(notice);
        });
        return id;
    }

    /// <summary>
    /// Closes <paramref name="sessionId"/> through <c>session.close</c>: it keeps its history and takes no more messages. The list
    /// follows; a refusal is said in <see cref="Notice"/>.
    /// </summary>
    public async Task CloseSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (link.Connection is not { } connection)
        {
            return;
        }

        if (await SessionStarts.CloseAsync(connection, sessionId, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            ui.Post(() => Say(connection, refused));
            return;
        }

        link.Refresh();
    }

    /// <summary>Whether a turn of <paramref name="sessionId"/> runs, as the Host lists it: what keeps a page nobody sees (2026-12-12).</summary>
    public async Task<bool> TurnRunningAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (link.Connection is not { } connection)
        {
            return true;
        }

        IReadOnlyList<SessionItem> listed = await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false);
        return listed.FirstOrDefault(session => string.Equals(session.SessionId, sessionId, StringComparison.Ordinal)) is { IsRunning: true };
    }

    /// <summary>
    /// Selects the session a supervised native Preview request belongs to before its page opens. This is deliberately in the shell rather
    /// than an automation layer: a headless owner has no person whose selection can be displaced, and WebView2 needs a real session view
    /// to be arranged before its first compositor capture. The ordinary desktop never assigns this hook.
    /// </summary>
    public async Task PreparePreviewSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (link.Connection is not { } connection)
        {
            return;
        }

        IReadOnlyList<SessionItem> listed = await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false);
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            try
            {
                if (cancellationToken.IsCancellationRequested || !ReferenceEquals(connection, link.Connection))
                {
                    prepared.TrySetCanceled(cancellationToken);
                    return;
                }

                replace(listed);
                shell.SelectedSession = shell.Sessions.FirstOrDefault(session => string.Equals(session.SessionId, sessionId, StringComparison.Ordinal));
                prepared.TrySetResult();
            }
            catch (InvalidOperationException failure)
            {
                prepared.TrySetException(failure);
            }
        });
        await prepared.Task.WaitAsync(cancellationToken).ConfigureAwait(true);
    }
}
