using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Settings → Memories (owner memory of 2026-12-12): what the model is told about the owner, which it is given with every message of every
/// session, as <c>memory.list</c> gives it, active entries first. The owner adds one, edits one in place, deletes one after saying so a
/// second time, and turns one off and on again (archive and restore under the hood); each change is the owner's own and asks nothing, and
/// the list is read again from the Host's answer. Under it, each granted folder's entries, which the page lists and deletes. Two switches,
/// <c>session.settings</c> with no session, turn all memories about the owner, or all notes about folders, off for every session from its
/// next message; the entries are kept. Not "Working memory", which is a session's own notes.
/// </summary>
public sealed partial class MemoriesViewModel : SettingsPageModel
{
    public MemoriesViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The one plain line of what the entries are for, while memories about the owner are on.</summary>
    public const string GivenLine = "Every entry here that is on is given to the model with each message you send, in every session, as your standing instructions.";

    /// <summary>The line in its place while memories about the owner are off.</summary>
    public const string OffLine = "Memories about you are off: none of these is given to any model, in any session. They are kept, and you can still add, edit and delete them.";

    /// <summary>The line under the folders' entries, while notes about folders are on.</summary>
    public const string FolderLine = "What models keep about a folder you granted. It is given to them only in that folder, at most 16 at a time.";

    /// <summary>The line in its place while notes about folders are off.</summary>
    public const string FoldersOffLine = "Notes about folders are off: none is given to any model, and models cannot add any. They are kept.";

    /// <summary>The entries about the owner: active first, then archived.</summary>
    public ObservableCollection<MemoryEntryRow> Entries { get; } = [];

    /// <summary>The granted folders that have active entries.</summary>
    public ObservableCollection<FolderMemories> Folders { get; } = [];

    /// <summary>How many entries about the owner are active, of how many, as "3 of 40".</summary>
    [ObservableProperty]
    public partial string Count { get; private set; } = "0 of " + MemoryMethods.MostActive;

    /// <summary>Whether memories about the owner are given to the model: the master switch, on until the owner turns it off.</summary>
    [ObservableProperty]
    public partial bool OwnerOn { get; private set; } = true;

    /// <summary>Whether notes about folders are given to the model, on until the owner turns it off.</summary>
    [ObservableProperty]
    public partial bool FoldersOn { get; private set; } = true;

    /// <summary>The entry being edited in place; null when none is.</summary>
    [ObservableProperty]
    public partial string? Editing { get; set; }

    /// <summary>The entry whose deletion waits for the owner's second word; null when none does.</summary>
    [ObservableProperty]
    public partial string? Confirming { get; set; }

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        MemoryListBody mine = await Calls.CallAsync<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, new MemoryScopeBody(Archived: true), cancellationToken).ConfigureAwait(false);
        WorkspaceListBody granted = await Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        SessionSettingsBody settings = await Calls.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), cancellationToken).ConfigureAwait(false);
        var folders = new List<FolderMemories>();
        foreach (WorkspaceInfoBody workspace in granted.Workspaces)
        {
            MemoryListBody kept = await Calls.CallAsync<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, new MemoryScopeBody(workspace.WorkspaceId), cancellationToken).ConfigureAwait(false);
            if (kept.Entries.Count > 0)
            {
                folders.Add(new FolderMemories(workspace.WorkspaceId, workspace.RootPath, [.. kept.Entries.Select(entry => MemoryEntryRow.Of(entry, workspace.WorkspaceId))]));
            }
        }

        Ui.Post(() =>
        {
            Count = $"{mine.ActiveCount} of {mine.MostActive}";
            Take(settings);
            Entries.Clear();
            foreach (MemoryEntryBody entry in mine.Entries)
            {
                Entries.Add(MemoryEntryRow.Of(entry));
            }

            Folders.Clear();
            foreach (FolderMemories folder in folders)
            {
                Folders.Add(folder);
            }
        });
        return mine.Entries.Count == 0 && folders.Count == 0;
    }

    /// <summary>Adds <paramref name="text"/> as an entry about the owner; true when the Host kept it.</summary>
    public Task<bool> AddAsync(string text, CancellationToken cancellationToken) =>
        !CanChange || string.IsNullOrWhiteSpace(text)
            ? Task.FromResult(false)
            : ChangeAsync(() => Calls.CallAsync<MemoryAddBody, MemoryListBody>(MemoryMethods.Add, new MemoryAddBody(text.Trim()), cancellationToken), "Added: the model is given it from your next message", cancellationToken);

    /// <summary>Changes the text of <paramref name="row"/> to <paramref name="text"/>, and ends the edit when the Host kept it.</summary>
    public Task<bool> EditAsync(MemoryEntryRow row, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange || string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult(false);
        }

        return string.Equals(text.Trim(), row.Text, StringComparison.Ordinal)
            ? Task.FromResult(Ended())
            : ChangeAsync(() => Calls.CallAsync<MemoryEditBody, MemoryListBody>(MemoryMethods.Edit, new MemoryEditBody(row.Id, text.Trim(), WorkspaceId: row.WorkspaceId), cancellationToken), "Saved", cancellationToken);

        bool Ended()
        {
            Ui.Post(() => Editing = null);
            return true;
        }
    }

    /// <summary>
    /// Turns memories about the owner (<paramref name="folders"/> false) or notes about folders on or off for every session, from each one's
    /// next message, at once; the entries are kept either way.
    /// </summary>
    public Task<bool> SwitchAsync(bool folders, bool on, CancellationToken cancellationToken) =>
        !CanChange || on == (folders ? FoldersOn : OwnerOn)
            ? Task.FromResult(on == (folders ? FoldersOn : OwnerOn))
            : SaveAsync(
                async () =>
                {
                    SessionSettingsSetBody body = folders ? new SessionSettingsSetBody(FolderMemory: on) : new SessionSettingsSetBody(OwnerMemory: on);
                    SessionSettingsBody now = await Calls.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, body, cancellationToken).ConfigureAwait(false);
                    Ui.Post(() => Take(now));
                },
                on ? "Turned on: the model is given them from your next message" : "Turned off: no model is given them from your next message");

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, AgentMethods.Changed, StringComparison.Ordinal)
            && IpcBody.Decode<SessionSettingsBody>(envelope.Body) is { SessionId: null } settings)
        {
            Ui.Post(() => Take(settings));
        }
    }

    private void Take(SessionSettingsBody settings) => (OwnerOn, FoldersOn) = (settings.OwnerMemory != false, settings.FolderMemory != false);

    /// <summary>Turns an active <paramref name="row"/> off: it is kept, and not given to the model until it is turned on again.</summary>
    public Task<bool> TurnOffAsync(MemoryEntryRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !CanChange || !row.IsActive
            ? Task.FromResult(false)
            : ChangeAsync(() => Calls.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Archive, new MemoryRefBody(row.Id, row.WorkspaceId), cancellationToken), "Turned off: the model is not given it from your next message", cancellationToken);
    }

    /// <summary>Turns a <paramref name="row"/> that is off on again: the model is given it from the next message.</summary>
    public Task<bool> TurnOnAsync(MemoryEntryRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !CanChange || row.IsActive
            ? Task.FromResult(false)
            : ChangeAsync(() => Calls.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Restore, new MemoryRefBody(row.Id, row.WorkspaceId), cancellationToken), "Turned on: the model is given it from your next message", cancellationToken);
    }

    /// <summary>
    /// Deletes <paramref name="row"/> for good, but only once the owner said so a second time: the first call asks, as
    /// <see cref="Confirming"/>, and the second deletes. Nothing deleted is given to a model again or can be restored here.
    /// </summary>
    public Task<bool> DeleteAsync(MemoryEntryRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange)
        {
            return Task.FromResult(false);
        }

        if (!string.Equals(Confirming, row.Id, StringComparison.Ordinal))
        {
            Ui.Post(() => (Confirming, Editing) = (row.Id, null));
            return Task.FromResult(false);
        }

        return ChangeAsync(() => Calls.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Delete, new MemoryRefBody(row.Id, row.WorkspaceId), cancellationToken), "Deleted for good", cancellationToken);
    }

    /// <summary>Puts <paramref name="row"/> in its edit box, or ends the edit when it is null.</summary>
    public void Edit(MemoryEntryRow? row) => (Editing, Confirming) = (row?.Id, null);

    /// <summary>Keeps the entry whose deletion was asked about.</summary>
    public void Keep() => Confirming = null;

    private Task<bool> ChangeAsync(Func<Task<MemoryListBody>> call, string done, CancellationToken cancellationToken) => SaveAsync(
        async () =>
        {
            _ = await call().ConfigureAwait(false);
            Ui.Post(() => (Editing, Confirming) = (null, null));
            bool empty = await ReadAsync(cancellationToken).ConfigureAwait(false);
            Ui.Post(() => State = empty ? SettingsPageState.Empty : SettingsPageState.Ready);
        },
        done);
}
