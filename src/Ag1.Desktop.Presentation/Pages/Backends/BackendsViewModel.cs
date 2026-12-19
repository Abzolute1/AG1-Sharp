using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Models → Backends: the llama.cpp builds that run local models, side by side in one frame; a name and a description changed in place,
/// the default chosen, a backend removed only after the owner is told what happens to its folder and to the models pinned to it; the
/// owner's own folder added where it lies; and "Download llama.cpp" with its plan, then the same live download row as Local models.
/// Every change is the Host's to make (<see cref="LocalMethods"/>) and what shows after is its answer.
/// </summary>
public sealed partial class BackendsViewModel : SettingsPageModel
{
    private readonly SettingsDownloads _downloads;

    public BackendsViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
        Planner = new LlamaPlanner(calls, ui, Follow);
        _downloads = new SettingsDownloads("llamacpp", calls, ui, Ready, DownloadsChanged, words => Note = words);
    }

    /// <summary>The page's lead: what a backend is, and that one started by its own command is added with the command line for now.</summary>
    public const string Lead = "The programs that run your local models. A model runs on the default backend unless it is pinned to another in Local models. One started by its own command, such as Strata's launcher, is added with: ag1s local backends add-command";

    /// <summary>The backends, in the Host's order (newest first).</summary>
    public ObservableCollection<BackendRow> Backends { get; } = [];

    /// <summary>The llama.cpp downloads not yet done: running, paused or failed.</summary>
    public ObservableCollection<DownloadRow> Downloads => _downloads.Rows;

    /// <summary>"Download llama.cpp".</summary>
    public LlamaPlanner Planner { get; }

    /// <summary>How many backends there are, for the count in the left list.</summary>
    [ObservableProperty]
    public partial int Count { get; private set; }

    /// <summary>Whether any download is not yet done.</summary>
    public bool HasDownloads => Downloads.Count > 0;

    /// <summary>Why a window that is not the owner's cannot change anything here; empty for the owner's.</summary>
    public string Refusal => CanChange ? string.Empty : "Only the owner's window can add, change or remove backends. This window can look but not change.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        long started = _downloads.BeginRead();
        BackendListBody backends = await Calls.CallAsync<EmptyBody, BackendListBody>(LocalMethods.BackendList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        DownloadListBody downloads = await Calls.CallAsync<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() =>
        {
            if (_downloads.IsCurrent(started))
            {
                Show(backends);
                _downloads.Reconcile(started, downloads);
            }
        });
        return backends.Backends.Count == 0;
    }

    protected override bool EmptyAfterRead(bool empty) => Backends.Count == 0 && !HasDownloads;

    /// <summary>Opens or closes <paramref name="row"/>'s details in place; opening one closes any other.</summary>
    public void Toggle(BackendRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        bool open = !row.IsOpen;
        foreach (BackendRow other in Backends.Where(other => other.IsOpen && !ReferenceEquals(other, row)))
        {
            other.IsOpen = false;
            other.IsRemoving = false;
        }

        row.IsOpen = open;
        row.IsRemoving = false;
    }

    /// <summary>Saves <paramref name="row"/>'s name as its field holds it, when it changed; an empty name is refused here and the old one comes back.</summary>
    public Task<bool> RenameAsync(BackendRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.NameEdited)
        {
            return Task.FromResult(true);
        }

        string name = row.NameText.Trim();
        if (name.Length == 0)
        {
            row.NameText = row.Name;
            Note = "A backend needs a name. Its name was kept.";
            return Task.FromResult(false);
        }

        return Change(row, () => Calls.CallAsync<BackendChangeBody, BackendListBody>(LocalMethods.BackendRename, new BackendChangeBody(row.Id, name), cancellationToken), "Saved");
    }

    /// <summary>Saves <paramref name="row"/>'s description as its field holds it, when it changed; an empty one removes it.</summary>
    public Task<bool> DescribeAsync(BackendRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.DescriptionEdited)
        {
            return Task.FromResult(true);
        }

        string text = row.DescriptionText.Trim();
        return Change(row, () => Calls.CallAsync<BackendChangeBody, BackendListBody>(LocalMethods.BackendDescribe, new BackendChangeBody(row.Id, text), cancellationToken), "Saved");
    }

    /// <summary>Makes <paramref name="row"/> the default backend; models pinned to another keep theirs.</summary>
    public Task<bool> SetDefaultAsync(BackendRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.IsDefault
            ? Task.FromResult(true)
            : Change(row, () => Calls.CallAsync<BackendChangeBody, BackendListBody>(LocalMethods.BackendSetDefault, new BackendChangeBody(row.Id), cancellationToken), null);
    }

    /// <summary>
    /// "Remove": the first press says what will happen (which models are pinned to it, whether its folder is deleted or only forgotten);
    /// the second removes it, insisting only when models are pinned to it, which then use the default.
    /// </summary>
    public async Task RemoveAsync(BackendRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange || row.IsBusy || !Backends.Contains(row))
        {
            return;
        }

        if (!row.IsRemoving)
        {
            row.IsRemoving = true;
            return;
        }

        var body = new BackendRemoveBody(row.Id, Force: row.Body.PinnedModels.Count > 0);
        _ = await Change(row, () => Calls.CallAsync<BackendRemoveBody, BackendListBody>(LocalMethods.BackendRemove, body, cancellationToken), null).ConfigureAwait(false);
    }

    /// <summary>Adds the folder at <paramref name="path"/> (or its <c>llama-server.exe</c>) as a backend, used where it lies.</summary>
    public async Task AddAsync(string path, CancellationToken cancellationToken)
    {
        if (!CanChange || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _ = await KeepAsync(async () =>
        {
            BackendListBody answer = await Calls.CallAsync<BackendAddBody, BackendListBody>(LocalMethods.BackendAdd, new BackendAddBody(path), cancellationToken).ConfigureAwait(false);
            Ui.Post(() =>
            {
                Show(answer);
                State = answer.Backends.Count > 0 ? SettingsPageState.Ready : State;
            });
            return answer.Message ?? "Added. Its folder is used where it lies; nothing was copied.";
        }).ConfigureAwait(false);
    }

    /// <summary>Pauses <paramref name="row"/>, keeping what was fetched; or resumes it when paused.</summary>
    public Task PauseOrResumeAsync(DownloadRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return _downloads.PauseOrResumeAsync(row, cancellationToken);
    }

    /// <summary>Cancels <paramref name="row"/>: stops it if it runs, then forgets it and deletes what it fetched.</summary>
    public Task CancelAsync(DownloadRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return _downloads.CancelAsync(row, cancellationToken);
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, LocalMethods.DownloadProgress, StringComparison.Ordinal))
        {
            DownloadBody progress = IpcBody.Decode<DownloadBody>(envelope.Body);
            if (_downloads.Accepts(progress))
            {
                Ui.Post(() => Follow(progress));
            }
        }
    }

    /// <summary>The backend a finished download made, to be opened once the backends are read again; null for none.</summary>
    private string? _made;

    /// <summary>
    /// Shows where a download is: its row follows; once ready it leaves the section, the Host's sentence of what it made is said
    /// (<c>Reason</c>), the backends are read again, and the new one (its id, <c>Result</c>) is opened among them at once.
    /// </summary>
    public void Follow(DownloadBody download)
    {
        ArgumentNullException.ThrowIfNull(download);
        _downloads.Follow(download);
    }

    private void Ready(DownloadBody download)
    {
        Note = download.Reason is { Length: > 0 } words ? words : download.Title + " is ready as a backend.";
        _made = download.Result;
        _ = LoadAsync(CancellationToken.None);
    }

    private void DownloadsChanged()
    {
        OnPropertyChanged(nameof(HasDownloads));
        if (State is SettingsPageState.Empty or SettingsPageState.Ready)
        {
            State = Backends.Count == 0 && !HasDownloads ? SettingsPageState.Empty : SettingsPageState.Ready;
        }
    }

    private void Show(BackendListBody list)
    {
        var open = Backends.Where(static row => row.IsOpen).Select(static row => row.Id).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, BackendRow> kept = Backends.ToDictionary(static row => row.Id, StringComparer.Ordinal);
        Backends.Clear();
        foreach (BackendBody backend in list.Backends)
        {
            BackendRow row = kept.TryGetValue(backend.Id, out BackendRow? existing) ? existing : new BackendRow(backend);
            row.Take(backend);
            row.IsOpen = _made is { } made ? string.Equals(backend.Id, made, StringComparison.Ordinal) : open.Contains(backend.Id);
            row.IsRemoving = false;
            Backends.Add(row);
        }

        _made = _made is { } wanted && Backends.Any(row => string.Equals(row.Id, wanted, StringComparison.Ordinal)) ? null : _made;

        Count = Backends.Count;
        if (Backends.Count == 0 && Downloads.Count == 0 && State == SettingsPageState.Ready)
        {
            State = SettingsPageState.Empty;
        }
    }

    /// <summary>Runs a change of <paramref name="row"/>; the note is <paramref name="done"/>, or the Host's own words when null.</summary>
    private async Task<bool> Change(BackendRow row, Func<Task<BackendListBody>> call, string? done)
    {
        if (!CanChange || !Backends.Contains(row))
        {
            return false;
        }

        Ui.Post(() => row.IsBusy = true);
        try
        {
            bool kept = await KeepAsync(async () =>
            {
                BackendListBody answer = await call().ConfigureAwait(false);
                Ui.Post(() => Show(answer));
                return done ?? answer.Message ?? "Saved";
            }).ConfigureAwait(false);
            if (!kept)
            {
                Ui.Post(() =>
                {
                    row.NameText = row.Name;
                    row.DescriptionText = row.Description;
                });
            }

            return kept;
        }
        finally
        {
            Ui.Post(() => row.IsBusy = false);
        }
    }

    /// <summary>Runs <paramref name="change"/> and shows the words it returns, or the refusal in plain words; true when it was kept.</summary>
    private async Task<bool> KeepAsync(Func<Task<string>> change)
    {
        try
        {
            string words = await change().ConfigureAwait(false);
            Ui.Post(() => Note = words);
            return true;
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = Plain(refused));
            return false;
        }
    }
}
