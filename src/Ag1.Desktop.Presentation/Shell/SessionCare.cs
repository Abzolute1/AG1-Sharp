using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The owner's housekeeping of sessions (the Host's session labels of 2026-12-03): rename in place, pin, archive and restore, delete,
/// and the Ultra switch. Each is one request; the list follows what the Host lists afterwards (<c>session.changed</c> asks for it again,
/// and the shell reads it once more at once). A refusal is said in <see cref="Notice"/> in plain words (<see cref="HostRefusals"/>), and
/// nothing is changed by the desktop itself.
/// </summary>
public sealed partial class SessionCare : ObservableObject
{
    /// <summary>The longest title the Host takes.</summary>
    public const int MaxTitle = 80;

    private readonly Func<HostConnection?> _connection;
    private readonly IUiDispatcher _ui;
    private readonly Action _refresh;

    public SessionCare(Func<HostConnection?> connection, IUiDispatcher ui, Action refresh)
    {
        _connection = connection;
        _ui = ui;
        _refresh = refresh;
    }

    /// <summary>What the Host answered that the list does not show: a refusal, or what a delete removed; null when nothing.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>Gives the session the owner's own title; an empty one goes back to the title its first prompt gives it.</summary>
    public Task<bool> RenameAsync(string sessionId, string title)
    {
        string trimmed = (title ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return CallAsync<SessionRenameBody, EmptyBody>(SessionMethods.Rename, new SessionRenameBody(SessionId.Parse(sessionId), trimmed.Length > MaxTitle ? trimmed[..MaxTitle] : trimmed), "The session was not renamed.");
    }

    /// <summary>Pins the session to the top of the list, or unpins it.</summary>
    public Task<bool> PinAsync(string sessionId, bool pinned) =>
        CallAsync<SessionPinBody, EmptyBody>(SessionMethods.Pin, new SessionPinBody(SessionId.Parse(sessionId), pinned), pinned ? "The session was not pinned." : "The session was not unpinned.");

    /// <summary>Archives the session, or restores it.</summary>
    public Task<bool> ArchiveAsync(string sessionId, bool archived) =>
        CallAsync<SessionArchiveBody, EmptyBody>(SessionMethods.Archive, new SessionArchiveBody(SessionId.Parse(sessionId), archived), archived ? "The session was not archived." : "The session was not restored.");

    /// <summary>
    /// Sets the session's own access level (<c>session.mode.set</c>); it counts from its next action. A level looser than the policy's
    /// is asked about in the approval sheet; null lets it follow the policy's again.
    /// </summary>
    public Task<bool> SetModeAsync(string sessionId, string? mode) =>
        CallAsync<SessionModeSetBody, SessionInfoBody>(AccessMethods.SessionModeSet, new SessionModeSetBody(SessionId.Parse(sessionId), mode), "The access was not changed.");

    /// <summary>Turns Ultra on or off for the session's next turns, where its model offers it.</summary>
    public Task<bool> SetUltraAsync(string sessionId, bool on) =>
        CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(SessionId.Parse(sessionId), Ultra: on), "Ultra was not changed.");

    /// <summary>
    /// Continues a session that was paused because the app or the background service closed (<c>session.resume</c>): it takes messages
    /// again. Opening such a session does this by itself; its menu offers it again when that was refused.
    /// </summary>
    public Task<bool> ResumeAsync(string sessionId) =>
        CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(SessionId.Parse(sessionId)), "This session was paused when the app closed and could not continue.");

    /// <summary>Deletes the session for good, after the one confirmation the view asks; the Host says what it removed.</summary>
    public async Task<bool> DeleteAsync(string sessionId)
    {
        if (_connection() is not { } connection)
        {
            return false;
        }

        try
        {
            SessionDeleteResultBody deleted = await connection.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(SessionId.Parse(sessionId)), CancellationToken.None).ConfigureAwait(false);
            _ui.Post(() => Notice = deleted.Note.Length > 0 ? deleted.Note : null);
            _refresh();
            return true;
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => Notice = HostRefusals.Words(refused, "The session was not deleted."));
            return false;
        }
    }

    /// <summary>
    /// While a folder is being prepared (<c>workspace.grant.progress</c>), what the sidebar says in place: "Preparing the folder: 1,240
    /// of 3,000 files and folders"; empty once it is done.
    /// </summary>
    [ObservableProperty]
    public partial string GrantProgress { get; private set; } = string.Empty;

    /// <summary>How far the folder's preparation is, from 0 to 1, for the thin bar under the line; 0 when unknown.</summary>
    [ObservableProperty]
    public partial double GrantFill { get; private set; }

    /// <summary>One event of the subscription: a folder's preparation moved on.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, UiMethods.WorkspaceGrantProgress, StringComparison.Ordinal) && IpcBody.Decode<WorkspaceGrantProgressBody>(envelope.Body) is { } progress)
        {
            (string words, double fill) = GrantWords(progress);
            _ui.Post(() => (GrantProgress, GrantFill) = (words, fill));
        }
    }

    /// <summary>A preparation's stage in words, and how far it is.</summary>
    public static (string Words, double Fill) GrantWords(WorkspaceGrantProgressBody progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        return progress.Stage switch
        {
            "surveying" => ("Preparing the folder: counting its files", 0),
            "propagating" when progress.Total > 0 => (string.Create(culture, $"Preparing the folder: {progress.Done:N0} of {progress.Total:N0} files and folders"), Math.Clamp((double)progress.Done / progress.Total, 0, 1)),
            "propagating" => ("Preparing the folder", 0),
            "verifying" => ("Preparing the folder: checking it", 1),
            _ => (string.Empty, 0),
        };
    }

    /// <summary>Lets the last notice go.</summary>
    public void Dismiss() => Notice = null;

    private async Task<bool> CallAsync<TRequest, TResponse>(string method, TRequest body, string refusedWords)
        where TRequest : class
        where TResponse : class
    {
        if (_connection() is not { } connection)
        {
            return false;
        }

        try
        {
            _ = await connection.CallAsync<TRequest, TResponse>(method, body, CancellationToken.None).ConfigureAwait(false);
            _ui.Post(() => Notice = null);
            _refresh();
            return true;
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => Notice = HostRefusals.Words(refused, refusedWords));
            return false;
        }
    }
}
