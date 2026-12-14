using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The composer's folder line and its chooser (plan revision 150; the owner's of 2026-12-04): while a chat has no turn, the folder it
/// works in can be changed there. Choosing a granted folder opens a blank session in it through New session's own call; choosing another
/// asks the Host to grant it through the Workspaces page's own grant, which asks the owner in the approval window, then opens a blank
/// session there. The Host keeps a session's folder for its life, so the chat is never moved: the words typed so far are carried to the
/// session opened. A folder the Host would refuse is refused first in one sentence, and one of the profile's large folders is asked about
/// once more. One quiet line under the folder line says what happened, or offers a folder the message names.
/// </summary>
public sealed partial class FolderChooserModel : ObservableObject
{
    /// <summary>How long the typing must pause before the message is read for a folder.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(400);

    private readonly IFolderCalls _calls;
    private readonly BroadPlaces _places;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly Func<string, bool> _isLocalFolder;
    private string? _pending;
    private CancellationTokenSource? _typing;

    public FolderChooserModel(IFolderCalls calls, BroadPlaces places, IUiDispatcher ui, TimeProvider time, Func<string, bool>? isLocalFolder = null)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(time);
        (_calls, _places, _ui, _time, _isLocalFolder) = (calls, places, ui, time, isLocalFolder ?? FolderHints.IsLocalFolder);
    }

    /// <summary>The line under the folder line: what became of a choice, a question, or the offer of a folder the message names; empty for none.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>The words of the line's one action ("Work there"); empty when it has none.</summary>
    [ObservableProperty]
    public partial string Action { get; private set; } = string.Empty;

    /// <summary>Whether a choice is on its way: a grant waits for the owner's answer, or the session is being opened.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>The folder the message names and the line offers; empty when it offers none.</summary>
    [ObservableProperty]
    public partial string Offered { get; private set; } = string.Empty;

    /// <summary>The folders to choose from, the most recently used first; on a refusal, the chats' folder alone and why.</summary>
    public async Task<IReadOnlyList<WorkspaceChoice>> ChoicesAsync(IEnumerable<SessionItem> sessions, CancellationToken cancellationToken)
    {
        try
        {
            return WorkspaceChoices.Of(await _calls.GrantedAsync(cancellationToken).ConfigureAwait(false), sessions);
        }
        catch (HostCallException refused)
        {
            Say(Pages.SettingsPageModel.Plain(refused));
            return WorkspaceChoices.Of([], sessions);
        }
    }

    /// <summary>
    /// Opens a blank session in <paramref name="choice"/>'s folder; the words <paramref name="typed"/> reads as it is opened, to be put back
    /// in the composer, or null when nothing was opened.
    /// </summary>
    public async Task<string?> ChooseAsync(WorkspaceChoice choice, Func<string> typed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(typed);
        Clear();
        return await OpenAsync(choice.WorkspaceId, typed, string.Empty, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Works in <paramref name="path"/>, a folder picked or offered: refused first when the Host would refuse it, asked about once more
    /// when it is one of the profile's large folders, granted when it is not yet, then opened as <see cref="ChooseAsync"/> opens a choice.
    /// </summary>
    public async Task<string?> ChoosePathAsync(string path, Func<string> typed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typed);
        Clear();
        (FolderVerdict verdict, string words) = await Task.Run(() => BroadFolders.Judge(path, _places), cancellationToken).ConfigureAwait(false);
        if (verdict == FolderVerdict.Refused)
        {
            Say(words);
            return null;
        }

        if (verdict == FolderVerdict.Wide)
        {
            _pending = FolderPaths.Normal(path);
            Say(words, "Work there");
            return null;
        }

        return await GoAsync(FolderPaths.Normal(path), typed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The line's action: works in the folder it asked about or offers; null when it has none or nothing was opened.</summary>
    public async Task<string?> ActAsync(Func<string> typed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typed);
        if (_pending is { } asked)
        {
            Clear();
            return await GoAsync(asked, typed, cancellationToken).ConfigureAwait(false);
        }

        return Offered.Length > 0 ? await ChoosePathAsync(Offered, typed, cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>Takes the line away: the question is not asked any more, and nothing changes.</summary>
    public void Clear()
    {
        _pending = null;
        _ui.Post(() => (Note, Action, Offered) = (string.Empty, string.Empty, string.Empty));
    }

    /// <summary>
    /// The message changed while the chat has no turn: once the typing has paused for <see cref="Quiet"/>, the folder it names outside
    /// <paramref name="workspacePath"/> is offered, read off the window's thread; a message naming none takes the offer away.
    /// </summary>
    public void Typed(string text, string workspacePath)
    {
        CancellationTokenSource? old = Interlocked.Exchange(ref _typing, new CancellationTokenSource());
        old?.Cancel();
        old?.Dispose();
        CancellationToken token = _typing!.Token;
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await Task.Delay(Quiet, _time, token).ConfigureAwait(false);
                    _ = await OfferAsync(text, workspacePath, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Typed again: the newer words are read instead.
                }
            },
            token);
    }

    /// <summary>
    /// Offers the folder <paramref name="text"/> names outside <paramref name="workspacePath"/>, as "Work in … instead?", unless a choice is
    /// on its way or a question waits on the line; takes an offer away when it names none. The folder offered, or null.
    /// </summary>
    public async Task<string?> OfferAsync(string text, string workspacePath, CancellationToken cancellationToken)
    {
        string? folder = await Task.Run(() => FolderHints.Find(text, workspacePath, _isLocalFolder, _places), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        _ui.Post(() =>
        {
            if (IsBusy || _pending is not null)
            {
                return;
            }

            if (folder is not null)
            {
                (Note, Action, Offered) = ("Work in " + folder + " instead?", "Work there", folder);
            }
            else if (Offered.Length > 0)
            {
                (Note, Action, Offered) = (string.Empty, string.Empty, string.Empty);
            }
        });
        return folder;
    }

    /// <summary>Works in <paramref name="path"/>: its workspace when it is one or lies in one, else granted first.</summary>
    private async Task<string?> GoAsync(string path, Func<string> typed, CancellationToken cancellationToken)
    {
        IReadOnlyList<(string WorkspaceId, string RootPath)> granted;
        try
        {
            granted = await _calls.GrantedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException refused)
        {
            Say(Pages.SettingsPageModel.Plain(refused));
            return null;
        }

        string final = await Task.Run(() => FolderPaths.Final(path), cancellationToken).ConfigureAwait(false);
        bool chats(string root) => FolderPaths.Same(root, WorkspaceChoices.ChatsFolder);
        if (granted.FirstOrDefault(workspace => FolderPaths.Same(workspace.RootPath, path) || FolderPaths.Same(workspace.RootPath, final)) is { WorkspaceId: not null } same)
        {
            return await OpenAsync(chats(same.RootPath) ? null : same.WorkspaceId, typed, string.Empty, cancellationToken).ConfigureAwait(false);
        }

        if (granted.FirstOrDefault(workspace => FolderPaths.IsOrIsInside(path, workspace.RootPath) || FolderPaths.IsOrIsInside(final, workspace.RootPath)) is { WorkspaceId: not null } holding)
        {
            string said = path + " is inside " + holding.RootPath + ", which is already a workspace, so the chat works there.";
            return await OpenAsync(chats(holding.RootPath) ? null : holding.WorkspaceId, typed, said, cancellationToken).ConfigureAwait(false);
        }

        if (granted.FirstOrDefault(workspace => FolderPaths.IsOrIsInside(workspace.RootPath, path) || FolderPaths.IsOrIsInside(workspace.RootPath, final)) is { WorkspaceId: not null } held)
        {
            Say(path + " holds " + held.RootPath + ", which is already a workspace, and workspaces cannot overlap; choose that one, or a folder that does not hold it.");
            return null;
        }

        _ui.Post(() => (IsBusy, Note) = (true, "Waiting for you to allow " + Pages.WorkspaceRow.NameOf(path) + " in the approval window…"));
        (string? id, string problem) = await _calls.GrantAsync(path, cancellationToken).ConfigureAwait(false);
        _ui.Post(() => (IsBusy, Note) = (false, string.Empty));
        if (id is null)
        {
            Say(problem);
            return null;
        }

        return await OpenAsync(id, typed, string.Empty, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens the blank session, then reads the words to carry over, and says <paramref name="said"/> on the line.</summary>
    private async Task<string?> OpenAsync(string? workspaceId, Func<string> typed, string said, CancellationToken cancellationToken)
    {
        _ui.Post(() => IsBusy = true);
        try
        {
            await _calls.OpenAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }

        Say(said);

        // The composer is the window's: its words are read on the window's thread, as they stand once the session is open.
        var words = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => words.SetResult(typed()));
        return await words.Task.ConfigureAwait(false);
    }

    private void Say(string words, string action = "") => _ui.Post(() => (Note, Action, Offered) = (words, action, string.Empty));
}
