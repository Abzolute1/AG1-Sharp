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
    internal async Task<string?> StartAsync(string? workspaceId, CancellationToken cancellationToken, string? movingFrom = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (link.Connection is not { } connection)
        {
            return null;
        }

        // A grant can complete on a worker. Inspect the live session list and its drafts only
        // on the dispatcher. The caller must never receive the id of a chat we refused to open.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(link.Life, cancellationToken);
        (bool done, string? reused) = await OnUiAsync<(bool, string?)>(() =>
        {
            SessionItem? blank = BlankSessions.Reusable(shell.Sessions, workspaceId, shell.SelectedSession?.SessionId);
            if (!ReferenceEquals(connection, link.Connection) || !CanOpen(movingFrom, blank?.SessionId))
            {
                return (true, null);
            }

            if (blank is null)
            {
                return (false, null);
            }

            shell.SelectedSession = blank;
            noticeChanged(null);
            return (true, blank.SessionId);
        }, stop.Token).ConfigureAwait(false);
        if (done)
        {
            return reused;
        }

        (string? id, IReadOnlyList<SessionItem> sessions, string? notice) = await SessionStarts.CreateAsync(connection, workspaceId, stop.Token).ConfigureAwait(false);
        return await OnUiAsync(() =>
        {
            if (!ReferenceEquals(connection, link.Connection) || !CanOpen(movingFrom, id))
            {
                return null;
            }

            noticeChanged(notice);
            if (id is null)
            {
                return null;
            }

            replace(sessions);
            SessionItem? destination = shell.Sessions.FirstOrDefault(session => string.Equals(session.SessionId, id, StringComparison.Ordinal));
            if (destination is null || (movingFrom is not null && (!destination.IsBlank || destination.IsClosed || destination.Facts.Archived)))
            {
                return null;
            }

            shell.SelectedSession = destination;
            return id;
        }, stop.Token).ConfigureAwait(false);
    }

    private Task<T> OnUiAsync<T>(Func<T> apply, CancellationToken cancellationToken)
    {
        var reply = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                reply.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                reply.TrySetResult(apply());
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                reply.TrySetException(failure);
            }
        });
        return reply.Task.WaitAsync(cancellationToken);
    }

    private bool CanOpen(string? movingFrom, string? target)
    {
        if (movingFrom is null)
        {
            return true;
        }

        if (shell.SelectedSession is not { IsBlank: true, IsClosed: false } original || !string.Equals(original.SessionId, movingFrom, StringComparison.Ordinal)
            || shell.Conversation is not { Turns.Count: 0, IsSending: false, IsRunning: false } open
            || !string.Equals(open.SessionId, movingFrom, StringComparison.Ordinal))
        {
            return false;
        }

        if (target is not null && !string.Equals(target, movingFrom, StringComparison.Ordinal) && shell.Drafts.HasStoredDraft(target))
        {
            noticeChanged("That folder already has an unsent draft. Open it from the sidebar or finish your current draft here.");
            return false;
        }

        return true;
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
