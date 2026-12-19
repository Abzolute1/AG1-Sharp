using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;
using Ag1.Host.LocalModels.Backends;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.LocalModels.Sources;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.LocalModels;

/// <summary>
/// Local models in the Host (owner's decisions of 2026-12-03): the library, this PC, the per-model settings, the backends and the
/// downloads, under the Host's own <c>local</c> folder of its data directory. Composed once by the runtime. The desktop's
/// <c>local-server.txt</c> is read into it once, at the first use, so the owner's tuned build and settings are there from the start.
/// </summary>
internal sealed class LocalModelService
{
    /// <summary>The folder under the data directory that holds the library, the settings, the backends and the downloads.</summary>
    public const string DirectoryName = "local";

    /// <summary>How long the model <see cref="Startable"/> found is kept.</summary>
    public static readonly TimeSpan StartableFor = TimeSpan.FromSeconds(30);

    private readonly string _localServerFile;
    private readonly TimeProvider _time;
    private readonly Lock _startableGate = new();
    private LocalStartable? _startable;
    private DateTimeOffset _startableAt = DateTimeOffset.MinValue;
    private readonly Lock _importGate = new();
    private bool _imported;

    /// <summary>The parts, for the data directory <paramref name="dataDirectory"/>.</summary>
    /// <param name="dataDirectory">The Host's data directory.</param>
    /// <param name="composition">A test's seams; null for the installed Host's.</param>
    /// <param name="time">The clock.</param>
    /// <param name="egress">The Host's one egress, which downloads go through.</param>
    /// <param name="publish">Tells every client that listens where a download is.</param>
    public LocalModelService(string dataDirectory, LocalComposition? composition, TimeProvider time, IEgressClient egress, Action<DownloadBody> publish)
    {
        _time = time;
        Directory = Path.Combine(dataDirectory, DirectoryName);
        _localServerFile = composition?.LocalServerFile ?? Path.Combine(dataDirectory, "desktop", "local-server.txt");
        string models = composition?.DownloadFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "models");
        Machine = new MachineSource(composition?.Machine ?? MachineReader.Read, time);
        Models = new ModelLibrary(Directory, models, time);
        var store = new BackendStore(Directory, time);
        Backends = new BackendMethods(store, Models);
        Settings = new ModelSettings(Models, Machine, id => store.Find(id) is not null);
        Library = new LocalLibraryMethods(Models, Machine, Backends.PinnedTo, Settings.OwnFit, Start);
        IEgressClient network = composition?.Egress ?? egress;
        Downloads = new DownloadEngine(Directory, network, time, composition?.FreeSpace ?? FreeSpace, publish);
        Downloads.Register(LlamaFinisher.Kind, new LlamaFinisher(store));
        Llama = new LlamaMethods(new LlamaReleases(network), Machine, Downloads, RuntimeInformation.OSArchitecture);
        Downloads.Register(ModelFinisher.Kind, new ModelFinisher(Models));
        HuggingFace = new HuggingFaceMethods(new HuggingFaceHub(network), Models, Machine, Downloads);
    }

    /// <summary>The Hugging Face models.</summary>
    public HuggingFaceMethods HuggingFace { get; }

    /// <summary>The llama.cpp downloads.</summary>
    public LlamaMethods Llama { get; }

    /// <summary>The downloads.</summary>
    public DownloadEngine Downloads { get; }

    /// <summary>The Host's <c>local</c> folder.</summary>
    public string Directory { get; }

    /// <summary>This PC.</summary>
    public MachineSource Machine { get; }

    /// <summary>The models.</summary>
    public ModelLibrary Models { get; }

    /// <summary>The library's methods.</summary>
    public LocalLibraryMethods Library { get; }

    /// <summary>The per-model settings.</summary>
    public ModelSettings Settings { get; }

    /// <summary>The backends' methods.</summary>
    public BackendMethods Backends { get; }

    /// <summary>The free bytes of the disk that holds <paramref name="folder"/>.</summary>
    public static long FreeSpace(string folder) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

    /// <summary>Reads the desktop's <c>local-server.txt</c> into the library and the backends, once in the life of the data directory.</summary>
    public void EnsureImported()
    {
        // A second caller waits for the first, so it never reads a library the import is still filling.
        lock (_importGate)
        {
            if (_imported)
            {
                return;
            }

            try
            {
                LocalServerImport.Run(_localServerFile, Models, Backends.Store);
                _imported = true;
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or Ag1.Domain.Errors.Ag1Exception)
            {
                // A file that cannot be read now is read at the next use; nothing was marked as read.
            }
        }
    }

    /// <summary>Forgets the model <see cref="Startable"/> found, after the library, a model's settings or the backends changed.</summary>
    public void Changed()
    {
        lock (_startableGate)
        {
            _startableAt = DateTimeOffset.MinValue;
        }
    }

    /// <summary>
    /// The sampling a request with reasoning off carries for the model in <paramref name="modelFile"/>, as a server on this PC names it
    /// (D-P8-94): the card's non-thinking values when the file is, by its full path, one of a library model's files and its header says a
    /// family that has them; null for any other path, a path that is not full, or a library that cannot be read now.
    /// </summary>
    public Ag1.Domain.Providers.WireSampling? OffSamplingOf(string modelFile) => PublisherSampling.OffOf(Models, modelFile);

    /// <summary>Whether the model in <paramref name="modelFile"/>, as a server on this PC names it, is the library's Qwen 4 (row D-P8-105).</summary>
    public bool LongAnswersOf(string modelFile) => PublisherSampling.IsQwen4(Models, modelFile);

    /// <summary>
    /// The model the local server would be started with now, or null when none can be (2026-12-03): the model the owner chose to start it
    /// with when that one can run (D-P8-97, 2026-12-04), otherwise the library's first model whose file is usable and fits this PC, and
    /// whose backend (pinned, else the default) has its server program. A choice made or cleared, like any other change of the library,
    /// is followed at once (<see cref="Changed"/>). The owner's <c>local-server.txt</c>
    /// is adopted first, so a model it names counts from the Host's first answer. Kept for <see cref="StartableFor"/>, as reading the
    /// library reads each model's header; one reading at a time, a second caller taking the first's.
    /// </summary>
    public LocalStartable? Startable()
    {
        lock (_startableGate)
        {
            if (_time.GetUtcNow() - _startableAt < StartableFor)
            {
                return _startable;
            }

            LocalStartable? found = null;
            try
            {
                EnsureImported();
                found = Find();
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or Ag1.Domain.Errors.Ag1Exception)
            {
                // A library that cannot be read has nothing to start.
            }

            (_startable, _startableAt) = (found, _time.GetUtcNow());
            return found;
        }
    }

    private LocalStartable? Find()
    {
        LocalModelListBody library = Library.List();
        if (library.Models.FirstOrDefault(model => string.Equals(model.Id, library.Start?.Id, StringComparison.Ordinal)) is not { } model)
        {
            return null;
        }

        string? context = Settings.Read(model.Id).Settings.FirstOrDefault(static setting => string.Equals(setting.Key, SettingCatalog.Context, StringComparison.Ordinal))?.Effective;
        return new LocalStartable(
            model.Id,
            model.Name,
            Path.GetFileNameWithoutExtension(model.Path),
            model.Quantisation,
            int.TryParse(context, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int tokens) ? tokens : null,
            model.Projector is not null);
    }

    /// <summary>
    /// Which of <paramref name="models"/> the local server starts with (D-P8-97, 2026-12-04): the one the owner chose when it can run, else
    /// the first, in the library's order, that can, as before the choice existed; with why the chosen one cannot, when it cannot.
    /// </summary>
    private LocalStartBody Start(IReadOnlyList<LocalModelBody> models)
    {
        (IReadOnlyList<BackendEntry> backends, string? defaultId) = Backends.Store.List();
        string? chosen = Models.StartChoice;
        string? why = null;
        if (chosen is not null)
        {
            why = models.FirstOrDefault(model => string.Equals(model.Id, chosen, StringComparison.Ordinal)) is { } model
                ? Blocker(model, backends, defaultId)
                : "it is no longer in the library";
            if (why is null)
            {
                return new LocalStartBody(chosen, chosen);
            }
        }

        return new LocalStartBody(chosen, models.FirstOrDefault(model => Blocker(model, backends, defaultId) is null)?.Id, why);
    }

    /// <summary>
    /// Why <paramref name="model"/> cannot be started now, in words that follow "it cannot start because"; null when it can: its file is
    /// usable, it is not too large for this PC, and its backend (pinned, else the default) has its server program.
    /// </summary>
    private string? Blocker(LocalModelBody model, IReadOnlyList<BackendEntry> backends, string? defaultId)
    {
        if (model.Problem is { } problem)
        {
            return "its file cannot be used: " + problem;
        }

        if (string.Equals(model.Fit?.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal))
        {
            return "it is too large for this PC";
        }

        string? backendId = Models.SettingsOf(model.Id).BackendId ?? defaultId;
        return backends.FirstOrDefault(backend => string.Equals(backend.Id, backendId, StringComparison.Ordinal)) switch
        {
            null when backendId is null => "no llama.cpp backend is set up",
            null => "the backend it is pinned to is gone",
            { HasCommand: true } backend when !File.Exists(backend.ServerPath()) => "its backend " + backend.Name + "'s program " + backend.Program + " is not there any more",
            { } backend when !File.Exists(backend.ServerPath()) => "its backend " + backend.Name + " has no " + BackendFolders.ServerName + " any more",
            _ => null,
        };
    }
}
