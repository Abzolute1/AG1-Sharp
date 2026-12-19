using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Models → Local models (LocalModels-v11): this PC in one line, the library with each model's fit, a model's settings in place, adding
/// a model file where it lies (the file picker or a dropped <c>.gguf</c>), the recommended downloads and the Downloading section; and
/// the one model the local server starts with, chosen across the rows (D-P8-97, 2026-12-04). Every change is the Host's to make
/// (<see cref="LocalMethods"/>) and what shows after is its answer.
/// </summary>
public sealed partial class LocalModelsViewModel : SettingsPageModel
{
    public LocalModelsViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
        Catalog = new ModelCatalog(calls, ui, Follow);
        _downloads = new SettingsDownloads("model", calls, ui, Ready, DownloadsChanged, words => Note = words);
        _import = new LocalModelImport(calls, ui, library =>
        {
            Show(library);
            State = SettingsPageState.Ready;
        }, words => Note = words);
    }

    private readonly SettingsDownloads _downloads;
    private readonly LocalModelImport _import;

    /// <summary>This PC, as parts of one line: "NVIDIA GeForce RTX 4090, 24 GB video memory", "64 GB memory", "16 processor cores".</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Machine { get; private set; } = [];

    /// <summary>The library, in the Host's order.</summary>
    public ObservableCollection<LocalModelRow> Models { get; } = [];

    /// <summary>The downloads not yet done: running, paused or failed.</summary>
    public ObservableCollection<DownloadRow> Downloads => _downloads.Rows;

    /// <summary>The backends a model can be pinned to, the default first, as names; ids in <see cref="BackendIds"/>.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Backends { get; private set; } = [];

    /// <summary>The backends' ids, in <see cref="Backends"/>' order; null stands for the default.</summary>
    public IReadOnlyList<string?> BackendIds { get; private set; } = [];

    /// <summary>The line said where a model's backend starts with its own command, to which its llama.cpp settings are not passed.</summary>
    public const string NotPassed = "Its backend starts with its own command, so these llama.cpp settings are not passed to it.";

    /// <summary>The backends started by their own command, and the default, as the Host said them last.</summary>
    private (IReadOnlySet<string> Command, string? Default) _commands = (new HashSet<string>(StringComparer.Ordinal), null);

    /// <summary><see cref="NotPassed"/> when <paramref name="row"/>'s backend (pinned, else the default) starts with its own command; empty otherwise.</summary>
    public string SettingsNote(LocalModelRow row) => row is not null && (row.BackendId ?? _commands.Default) is { } id && _commands.Command.Contains(id) ? NotPassed : string.Empty;

    /// <summary>"Download a model".</summary>
    public ModelCatalog Catalog { get; }

    /// <summary>How many models the library holds, for the count in the left list.</summary>
    [ObservableProperty]
    public partial int Count { get; private set; }

    /// <summary>Whether any download is not yet done.</summary>
    public bool HasDownloads => Downloads.Count > 0;

    /// <summary>
    /// The desktop's preferences, set by the view before it reads: the older model-menu choice in them is handed to the Host once
    /// (<see cref="LocalStartMigration"/>), and read for an older Host that keeps no start model. Null leaves them alone.
    /// </summary>
    public Design.DisplayPreferences? Preferences { get; set; }

    /// <summary>
    /// What the local server a page's own desktop started runs now, when it still runs (its plan); null when it started none, or when
    /// the desktop cannot say. Set by the view; it lets the page say when the running server serves another model than the one chosen.
    /// </summary>
    public Func<LocalLaunchPlan?>? Running { get; set; }

    /// <summary>What the choice "Start the local server with this model" says under it.</summary>
    public const string StartHelp = "The local server runs one model at a time. The model chosen here starts with it; if it cannot run on this PC, the first model that can starts instead.";

    /// <summary>The model the Host says the server starts with; null from a Host before 2026-12-04, which keeps no such choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseStart))]
    public partial LocalStartBody? Start { get; private set; }

    /// <summary>
    /// What the page says of the start when it is not plain from the rows: why the chosen model cannot start and which starts instead, and
    /// which model the server this desktop started runs now when it is another; empty otherwise.
    /// </summary>
    [ObservableProperty]
    public partial string StartNote { get; private set; } = string.Empty;

    /// <summary>Whether the model the server starts with can be chosen here: the Host keeps it, and this window may change it.</summary>
    public bool CanChooseStart => Start is not null && CanChange;

    /// <summary>
    /// Makes <paramref name="row"/> the model the local server starts with (<c>localmodel.start.set</c>), saved at once; what shows after
    /// is the Host's answer. True when it was kept.
    /// </summary>
    public Task<bool> ChooseStartAsync(LocalModelRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChooseStart || !Models.Contains(row))
        {
            return Task.FromResult(false);
        }

        if (string.Equals(Start?.ChosenId, row.Id, StringComparison.Ordinal))
        {
            return Task.FromResult(true);
        }

        return SaveAsync(
            async () =>
            {
                LocalModelListBody library = await Calls.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody(row.Id), cancellationToken).ConfigureAwait(false);
                Ui.Post(() => Show(library));
            },
            row.Name + " starts with the local server from now on.");
    }

    /// <summary>Marks the rows by the Host's start, or, for an older Host, by the desktop's older choice; and says what is not plain.</summary>
    private void MarkStart()
    {
        string? starts = Start is { } start ? start.Id : LocalLaunchPlans.Pick(Models.Select(static row => row.Body), Preferences?.LocalMenu)?.Id;
        string? held = Start is { Why: not null, ChosenId: { } chosen } ? chosen : null;
        foreach (LocalModelRow row in Models)
        {
            row.Starts = string.Equals(row.Id, starts, StringComparison.Ordinal);
            row.ChosenButHeld = string.Equals(row.Id, held, StringComparison.Ordinal);
        }

        StartNote = StartWords(Start, Models, Running?.Invoke());
    }

    /// <summary>
    /// The page's words on the start: "You chose Qwen 4 35B-A3B, but it cannot start now: it is too large for this PC. Qwen 3.6 35B-A3B
    /// starts instead." when the choice is held; "Qwen 3.6 35B-A3B is running now. Qwen 4 35B-A3B starts the next time the local server
    /// starts." when the server <paramref name="running"/> (one this desktop started) serves another model; empty otherwise.
    /// </summary>
    public static string StartWords(LocalStartBody? start, IReadOnlyCollection<LocalModelRow> rows, LocalLaunchPlan? running)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string? NameOf(string? id) => rows.FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.Ordinal))?.Name;
        var words = new List<string>();
        if (start is { Why: { } why } && NameOf(start.ChosenId) is { } chosen)
        {
            words.Add("You chose " + chosen + ", but it cannot start now: " + why + ". " + (NameOf(start.Id) is { } instead ? instead + " starts instead." : "No other model can start either."));
        }

        if (running is { ModelId: { } runs } && start?.Id is { } next && !string.Equals(runs, next, StringComparison.Ordinal) && NameOf(next) is { } nextName)
        {
            words.Add(running.Model + " is running now. " + nextName + " starts the next time the local server starts.");
        }

        return string.Join(' ', words);
    }

    /// <summary>The machine line's parts, as the Host reports the machine (<see cref="MachineWords"/>).</summary>
    public static IReadOnlyList<string> Describe(MachineBody machine) => MachineWords.Of(machine);

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        long started = _downloads.BeginRead();
        LocalModelListBody library = await Calls.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        if (Preferences is { } preferences)
        {
            library = await LocalStartMigration.RunAsync(Calls, preferences, library, cancellationToken).ConfigureAwait(false);
        }

        DownloadListBody downloads = await Calls.CallAsync<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        BackendListBody backends = await Calls.CallAsync<EmptyBody, BackendListBody>(LocalMethods.BackendList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() =>
        {
            if (!_downloads.IsCurrent(started))
            {
                return;
            }

            Show(library);
            _downloads.Reconcile(started, downloads);

            BackendIds = [null, .. backends.Backends.Select(static backend => (string?)backend.Id)];
            _commands = (backends.Backends.Where(static backend => backend.HasCommand).Select(static backend => backend.Id).ToHashSet(StringComparer.Ordinal), backends.DefaultId);
            Backends = ["The default" + (backends.Backends.FirstOrDefault(static backend => backend.IsDefault) is { } chosen ? " (" + chosen.Name + ")" : string.Empty), .. backends.Backends.Select(static backend => Named(backend))];
        });
        return library.Models.Count == 0;
    }

    protected override bool EmptyAfterRead(bool empty) => Models.Count == 0 && !HasDownloads;

    private void Ready(DownloadBody download)
    {
        Catalog.Completed(download.Id);
        Note = download.Reason is { Length: > 0 } words ? words : download.Title + " is ready in your models.";
        _made = download.Result;
        _ = LoadAsync(CancellationToken.None);
    }

    private void DownloadsChanged()
    {
        Catalog.Sync(Downloads);
        OnPropertyChanged(nameof(HasDownloads));
        if (State is SettingsPageState.Empty or SettingsPageState.Ready)
        {
            State = Models.Count == 0 && !HasDownloads ? SettingsPageState.Empty : SettingsPageState.Ready;
        }
    }

    /// <summary>A backend as the choice names it: "llama.cpp b6123 · my tuned build".</summary>
    private static string Named(BackendBody backend) => backend.Version is { } version && !backend.Name.Contains(version, StringComparison.Ordinal)
        ? "llama.cpp " + version + " · " + backend.Name
        : backend.Name;

    /// <summary>Opens or closes <paramref name="row"/>'s settings; opening reads them.</summary>
    public async Task ToggleAsync(LocalModelRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.IsOpen = !row.IsOpen;
        row.IsForgetting = false;
        if (!row.IsOpen)
        {
            return;
        }

        _ = await row.ApplyAsync(Ui, () => Calls.CallAsync<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsRead, new LocalModelRefBody(row.Id), cancellationToken),
            words => Note = words, saved: null, field: null).ConfigureAwait(false);
    }

    /// <summary>Saves <paramref name="setting"/> of <paramref name="row"/> as its field holds it; an empty field goes back to the suggestion.</summary>
    public Task<bool> WriteAsync(LocalModelRow row, LocalSettingRow setting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return !setting.Edited ? Task.FromResult(true) : WriteAsync(row, setting.Key, setting.ValueToSave, cancellationToken);
    }

    /// <summary>Saves <paramref name="value"/> as <paramref name="key"/> of <paramref name="row"/>: a choice or a switch, at once.</summary>
    public Task<bool> WriteAsync(LocalModelRow row, string key, string value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value };
        return Change(row, () => Calls.CallAsync<LocalSettingsWriteBody, LocalSettingsBody>(LocalMethods.SettingsWrite, new LocalSettingsWriteBody(row.Id, values), cancellationToken), field: key);
    }

    /// <summary>Pins <paramref name="row"/> to the backend at <paramref name="index"/> of <see cref="Backends"/>; the first is the default.</summary>
    public Task<bool> PinAsync(LocalModelRow row, int index, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (index < 0 || index >= BackendIds.Count || string.Equals(BackendIds[index], row.BackendId, StringComparison.Ordinal))
        {
            return Task.FromResult(true);
        }

        var body = new LocalSettingsWriteBody(row.Id, new Dictionary<string, string>(StringComparer.Ordinal), PinBackend: true, BackendId: BackendIds[index]);
        return Change(row, () => Calls.CallAsync<LocalSettingsWriteBody, LocalSettingsBody>(LocalMethods.SettingsWrite, body, cancellationToken));
    }

    /// <summary>Forgets <paramref name="row"/>'s own settings: every one follows the suggestion again.</summary>
    public Task<bool> ResetAsync(LocalModelRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Change(row, () => Calls.CallAsync<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsReset, new LocalModelRefBody(row.Id), cancellationToken), "Back to the suggested settings", reset: true);
    }

    /// <summary>
    /// "Forget this model": the first press asks, the second forgets. Its file stays where it is and its saved settings are kept, should
    /// it be added again.
    /// </summary>
    public async Task ForgetAsync(LocalModelRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange || !Models.Contains(row))
        {
            return;
        }

        if (!row.IsForgetting)
        {
            row.IsForgetting = true;
            return;
        }

        string name = row.Name;
        _ = await SaveAsync(
            async () =>
            {
                LocalModelListBody library = await Calls.CallAsync<LocalModelRefBody, LocalModelListBody>(LocalMethods.ModelRemove, new LocalModelRefBody(row.Id), cancellationToken).ConfigureAwait(false);
                Ui.Post(() => Show(library));
            },
            name + " was forgotten. Its file is where it was.").ConfigureAwait(false);
    }

    /// <summary>Registers selected GGUF files in place.</summary>
    public Task AddAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        _import.AddAsync(paths, cancellationToken);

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

    /// <summary>The model file a finished download made, to be opened once the library is read again; null for none.</summary>
    private string? _made;

    /// <summary>
    /// Shows where a download is: its row follows; once ready it leaves the section, the Host's sentence of what it made is said
    /// (<c>Reason</c>), and the library is read again with the new model (its file, <c>Result</c>) opened in it. The model the local
    /// server starts with stays the one chosen: a new model comes last in the library's order, and only the owner's choice changes it.
    /// </summary>
    public void Follow(DownloadBody download)
    {
        ArgumentNullException.ThrowIfNull(download);
        _downloads.Follow(download);
    }

    private void Show(LocalModelListBody library)
    {
        Machine = Describe(library.Machine);
        var open = Models.Where(static row => row.IsOpen).Select(static row => row.Id).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, LocalModelRow> kept = Models.ToDictionary(static row => row.Id, StringComparer.Ordinal);
        Models.Clear();
        foreach (LocalModelBody model in library.Models)
        {
            LocalModelRow row = kept.TryGetValue(model.Id, out LocalModelRow? existing) ? existing : new LocalModelRow(model);
            row.Body = model;
            row.IsOpen = _made is { } made ? string.Equals(model.Path, made, StringComparison.OrdinalIgnoreCase) : open.Contains(model.Id);
            Models.Add(row);
        }

        if (_made is { } file && Models.FirstOrDefault(row => string.Equals(row.Body.Path, file, StringComparison.OrdinalIgnoreCase)) is { } added)
        {
            _made = null;

            // An older Host's server follows the desktop's own choice, which takes the new model after those chosen; a newer Host keeps its start.
            if (library.Start is null && Preferences is { LocalMenu: { } menu } preferences && !menu.Contains(added.Id, StringComparer.Ordinal))
            {
                preferences.LocalMenu = [.. menu, added.Id];
            }
        }

        Start = library.Start;
        MarkStart();
        Count = Models.Count;
    }

    private Task<bool> Change(LocalModelRow row, Func<Task<LocalSettingsBody>> call, string done = "Saved", string? field = null, bool reset = false)
    {
        return CanChange && Models.Contains(row)
            ? row.ApplyAsync(Ui, call, words => Note = words, done, field, reset)
            : Task.FromResult(false);
    }
}
