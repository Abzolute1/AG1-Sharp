namespace Ag1.Contracts.Ipc;

/// <summary>
/// The methods of local models (owner's decisions of 2026-12-03): the model library, this PC's specification and the fit of each
/// model, per-model settings, the llama.cpp backends side by side, and downloads of llama.cpp and of models. What reads is open to
/// <c>automation</c>; what changes the owner's library, settings or backends, reaches the network, or starts a download is owner only.
/// </summary>
public static class LocalMethods
{
    /// <summary>Every model of the library with what its file says and whether it fits this PC; the watched folders; this PC.</summary>
    public const string ModelList = "localmodel.list";

    /// <summary>Owner only: adds a GGUF file where it lies; never copied or moved.</summary>
    public const string ModelAdd = "localmodel.add";

    /// <summary>Owner only: forgets a model; its file is never touched and its saved settings stay.</summary>
    public const string ModelRemove = "localmodel.remove";

    /// <summary>Owner only: watches a folder too, when one is named, and looks through every watched folder for models.</summary>
    public const string ModelScan = "localmodel.scan";

    /// <summary>Owner only: stops watching a folder; its models stay until removed.</summary>
    public const string FolderRemove = "localmodel.folder.remove";

    /// <summary>
    /// Owner only: chooses the model the local server starts with, or, with no model named, clears the choice (D-P8-97, 2026-12-04).
    /// The answer is the library, which says the model chosen and the one the server starts with now.
    /// </summary>
    public const string StartSet = "localmodel.start.set";

    /// <summary>One model in full: its facts, its fit with the suggested settings, and with its own.</summary>
    public const string ModelShow = "localmodel.show";

    /// <summary>A model's settings, each with a plain explanation, its value, the suggestion, and the exact <c>llama-server</c> arguments.</summary>
    public const string SettingsRead = "localmodel.settings.read";

    /// <summary>Owner only: saves some of a model's settings, or its pinned backend; the rest are kept.</summary>
    public const string SettingsWrite = "localmodel.settings.write";

    /// <summary>Owner only: forgets a model's saved settings, so every one follows the suggestion again.</summary>
    public const string SettingsReset = "localmodel.settings.reset";

    /// <summary>This PC: memory, processor and graphics adapters, and what of each a model may take.</summary>
    public const string Machine = "localmodel.machine";

    /// <summary>The backends side by side, which is the default, and the models pinned to each.</summary>
    public const string BackendList = "backend.list";

    /// <summary>Owner only: adds a folder holding <c>llama-server.exe</c> as a backend, by reference.</summary>
    public const string BackendAdd = "backend.add";

    /// <summary>
    /// Owner only: adds a backend started by its own command (a program and its arguments). The desktop later runs that program with
    /// the owner's rights, outside every sandbox: never the automation role's, never a model's.
    /// </summary>
    public const string BackendAddCommand = "backend.command.add";

    /// <summary>Owner only: names a backend.</summary>
    public const string BackendRename = "backend.rename";

    /// <summary>Owner only: gives a backend a short description.</summary>
    public const string BackendDescribe = "backend.describe";

    /// <summary>Owner only: removes a backend; one a model is pinned to only when forced, and the answer says which.</summary>
    public const string BackendRemove = "backend.remove";

    /// <summary>Owner only: makes a backend the default.</summary>
    public const string BackendSetDefault = "backend.default.set";

    /// <summary>Owner only: which llama.cpp build would be downloaded for this PC, and why; with <c>latest</c>, asks GitHub.</summary>
    public const string LlamaPlan = "llamacpp.plan";

    /// <summary>Owner only: downloads, verifies and unpacks a llama.cpp build into a new backend folder.</summary>
    public const string LlamaDownload = "llamacpp.download";

    /// <summary>The recommended models with their size, licence and fit on this PC, known before any download.</summary>
    public const string HuggingFaceCatalog = "huggingface.catalog";

    /// <summary>Owner only: reads a Hugging Face repository (or a repository/file reference) and the fit of each GGUF file in it.</summary>
    public const string HuggingFaceResolve = "huggingface.resolve";

    /// <summary>Owner only: downloads a model from Hugging Face into the models folder and adds it to the library.</summary>
    public const string HuggingFaceDownload = "huggingface.download";

    /// <summary>Every download the Host knows of, running, stopped, failed or done.</summary>
    public const string DownloadList = "download.list";

    /// <summary>Owner only: stops a download, keeping what it has, so it can be resumed.</summary>
    public const string DownloadCancel = "download.cancel";

    /// <summary>Owner only: resumes a stopped download from where it stopped.</summary>
    public const string DownloadResume = "download.resume";

    /// <summary>Owner only: forgets a download that is not running, and deletes what it had fetched.</summary>
    public const string DownloadDiscard = "download.discard";

    /// <summary>Event: where a download is, at a steady rate while it runs and at every change of stage. Not durable.</summary>
    public const string DownloadProgress = "download.progress";

    /// <summary>Every method of this family.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ModelList, ModelAdd, ModelRemove, ModelScan, FolderRemove, StartSet, ModelShow, SettingsRead, SettingsWrite, SettingsReset, Machine,
        BackendList, BackendAdd, BackendAddCommand, BackendRename, BackendDescribe, BackendRemove, BackendSetDefault,
        LlamaPlan, LlamaDownload, HuggingFaceCatalog, HuggingFaceResolve, HuggingFaceDownload,
        DownloadList, DownloadCancel, DownloadResume, DownloadDiscard,
    ];

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } =
    [
        ModelAdd, ModelRemove, ModelScan, FolderRemove, StartSet, SettingsWrite, SettingsReset,
        BackendAdd, BackendAddCommand, BackendRename, BackendDescribe, BackendRemove, BackendSetDefault,
        LlamaPlan, LlamaDownload, HuggingFaceResolve, HuggingFaceDownload,
        DownloadCancel, DownloadResume, DownloadDiscard,
    ];
}
