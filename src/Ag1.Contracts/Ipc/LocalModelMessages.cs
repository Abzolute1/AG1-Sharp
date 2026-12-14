namespace Ag1.Contracts.Ipc;

/// <summary><c>localmodel.add</c>, <c>localmodel.scan</c> (a folder, or none to look through the watched ones again) and <c>localmodel.folder.remove</c>.</summary>
/// <param name="Path">A full path: the model file, or the folder.</param>
public sealed record LocalPathBody(string? Path = null);

/// <summary>Names one model of the library: <c>localmodel.remove</c>, <c>localmodel.show</c>, <c>localmodel.settings.read</c> and <c>.reset</c>.</summary>
/// <param name="Id">Its identity.</param>
public sealed record LocalModelRefBody(string Id);

/// <summary><c>localmodel.start.set</c>: the model the local server starts with (D-P8-97).</summary>
/// <param name="Id">The model's identity; null clears the choice, and the first model that can run starts, as before any choice.</param>
public sealed record LocalStartSetBody(string? Id = null);

/// <summary>The answer of <c>localmodel.list</c>, <c>.remove</c>, <c>.scan</c>, <c>.folder.remove</c> and <c>.start.set</c>.</summary>
/// <param name="Models">Every model, in the order it came.</param>
/// <param name="Folders">The folders watched for models.</param>
/// <param name="DownloadFolder">Where a downloaded model goes.</param>
/// <param name="Machine">This PC.</param>
/// <param name="Start">Which model the local server starts with; null from a Host before 2026-12-04, which keeps no such choice.</param>
public sealed record LocalModelListBody(IReadOnlyList<LocalModelBody> Models, IReadOnlyList<string> Folders, string DownloadFolder, MachineBody Machine, LocalStartBody? Start = null);

/// <summary>
/// The model the local server starts with (D-P8-97, 2026-12-04): the one the owner chose when it can run here, otherwise the first of
/// the library, in its order, that can. A model can run when its file is usable, it is not too large for this PC, and its backend (pinned,
/// else the default) has its server program.
/// </summary>
/// <param name="ChosenId">The model the owner chose; null when none is chosen.</param>
/// <param name="Id">The model the server starts with now; null when none can run.</param>
/// <param name="Why">Why the chosen model cannot start now, in words, such as "its backend has no llama-server.exe"; null when it can or none is chosen.</param>
public sealed record LocalStartBody(string? ChosenId = null, string? Id = null, string? Why = null);

/// <summary>One model of the library.</summary>
/// <param name="Id">Its identity: it survives a rename or a move of its file.</param>
/// <param name="Name">Its name, from its file.</param>
/// <param name="Path">Its file, or the first part of a split model.</param>
/// <param name="Parts">Every file of it, first part first; one for a model in one file, none when it is missing.</param>
/// <param name="Bytes">Its size on disk, every part counted.</param>
/// <param name="Source">How it came: <c>added</c>, <c>folder</c>, <c>downloaded</c> or <c>imported</c>.</param>
/// <param name="Architecture">Its architecture, such as <c>qwen3moe</c>; null when it could not be read.</param>
/// <param name="Parameters">How many numbers its weights hold; null when it could not be read.</param>
/// <param name="SizeLabel">Its size as its publisher labels it, such as <c>35B-A3B</c>.</param>
/// <param name="Quantisation">How its weights are stored, such as <c>Q4_K_M</c>.</param>
/// <param name="TrainedContext">The context length it was trained for.</param>
/// <param name="ChatTemplate">Whether it carries its own chat template.</param>
/// <param name="Experts">For a mixture-of-experts model, its experts and those that answer each token, as <c>256 experts, 8 used</c>.</param>
/// <param name="Projector">The vision projector found beside it, which lets it see images.</param>
/// <param name="Problem">Why it is missing or cannot be used, in words; null when it is fine.</param>
/// <param name="Fit">Whether it fits this PC with the suggested settings.</param>
/// <param name="BackendId">The backend pinned to it; null for the default.</param>
public sealed record LocalModelBody(
    string Id,
    string Name,
    string Path,
    IReadOnlyList<string> Parts,
    long Bytes,
    string Source,
    string? Architecture = null,
    long? Parameters = null,
    string? SizeLabel = null,
    string? Quantisation = null,
    long? TrainedContext = null,
    bool ChatTemplate = false,
    string? Experts = null,
    string? Projector = null,
    string? Problem = null,
    FitBody? Fit = null,
    string? BackendId = null);

/// <summary>The answer of <c>localmodel.show</c>: the model, its fit with the suggestion, and its fit with its own settings.</summary>
/// <param name="Model">The model, with its fit with the suggested settings.</param>
/// <param name="Own">Its fit with its own settings; null when it has none saved.</param>
public sealed record LocalModelDetailBody(LocalModelBody Model, FitBody? Own = null);

/// <summary>Whether a model fits this PC, and the numbers behind it.</summary>
/// <param name="Verdict">One of <see cref="FitVerdicts"/>.</param>
/// <param name="Words">The verdict as a sentence, with the numbers that matter.</param>
/// <param name="Suggested">The settings suggested; null when it cannot be estimated.</param>
/// <param name="GpuBytes">What it needs on the graphics card.</param>
/// <param name="CpuBytes">What it needs in system memory.</param>
/// <param name="WeightsBytes">Its weights.</param>
/// <param name="KvBytes">Its memory of the conversation (the KV cache) at the context suggested.</param>
/// <param name="ComputeBytes">Its working buffers.</param>
/// <param name="GpuUsableBytes">What this PC's graphics card can give it.</param>
/// <param name="RamUsableBytes">What this PC's system memory can give it.</param>
public sealed record FitBody(string Verdict, string Words, SuggestedBody? Suggested = null, long GpuBytes = 0, long CpuBytes = 0, long WeightsBytes = 0, long KvBytes = 0, long ComputeBytes = 0, long GpuUsableBytes = 0, long RamUsableBytes = 0);

/// <summary>The settings the estimate suggests.</summary>
/// <param name="ContextLength">The context length.</param>
/// <param name="GpuLayers">The layers on the graphics card.</param>
/// <param name="CpuMoeLayers">The layers whose experts stay in system memory; 0 for a dense model.</param>
/// <param name="BatchSize">The batch.</param>
/// <param name="UBatchSize">The micro-batch.</param>
/// <param name="Threads">The processor threads.</param>
/// <param name="KvCacheType">The KV cache's precision.</param>
/// <param name="FlashAttention">Whether flash attention is on.</param>
public sealed record SuggestedBody(int ContextLength, int GpuLayers, int CpuMoeLayers, int BatchSize, int UBatchSize, int Threads, string KvCacheType, bool FlashAttention);

/// <summary>The words of a fit verdict on the wire.</summary>
public static class FitVerdicts
{
    /// <summary>Fits fully on the graphics card.</summary>
    public const string Gpu = "gpu";

    /// <summary>Fits with part on the processor, slower.</summary>
    public const string Partial = "partial";

    /// <summary>No graphics card to use: runs on the processor only, slow.</summary>
    public const string Cpu = "cpu";

    /// <summary>Too large for this PC.</summary>
    public const string TooLarge = "tooLarge";

    /// <summary>The file does not say enough to estimate.</summary>
    public const string Unknown = "unknown";
}

/// <summary>This PC, as <c>localmodel.machine</c> and <c>localmodel.list</c> describe it.</summary>
/// <param name="RamBytes">Its installed memory.</param>
/// <param name="RamAvailableBytes">Its memory free now.</param>
/// <param name="RamUsableBytes">What of its memory a model may take.</param>
/// <param name="CpuName">Its processor; null when unknown.</param>
/// <param name="PhysicalCores">Its processor's cores.</param>
/// <param name="LogicalCores">Its processor's threads.</param>
/// <param name="Gpus">Its graphics adapters, the one with the most memory first.</param>
/// <param name="GpuUsed">The adapter the estimate uses; null when none has enough memory.</param>
/// <param name="GpuUsableBytes">What of that adapter's memory a model may take.</param>
public sealed record MachineBody(long RamBytes, long RamAvailableBytes, long RamUsableBytes, int PhysicalCores, int LogicalCores, IReadOnlyList<GpuBody> Gpus, string? CpuName = null, string? GpuUsed = null, long GpuUsableBytes = 0);

/// <summary>One graphics adapter.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Vendor">Its maker: <c>NVIDIA</c>, <c>AMD</c>, <c>Intel</c> or <c>other</c>.</param>
/// <param name="DedicatedBytes">Its own memory.</param>
/// <param name="DriverVersion">Its driver, as its maker numbers it where known (NVIDIA's <c>616.92</c>), else as Windows does.</param>
public sealed record GpuBody(string Name, string Vendor, long DedicatedBytes, string? DriverVersion = null);

/// <summary>
/// <c>localmodel.settings.write</c>: the settings to change, by key, as text; an empty value goes back to the suggestion. Keys left
/// out are kept. With <paramref name="PinBackend"/>, <paramref name="BackendId"/> is pinned (null unpins).
/// </summary>
/// <param name="Id">The model.</param>
/// <param name="Values">The values to change.</param>
/// <param name="PinBackend">Whether to change the pinned backend.</param>
/// <param name="BackendId">The backend to pin; null for the default.</param>
public sealed record LocalSettingsWriteBody(string Id, IReadOnlyDictionary<string, string> Values, bool PinBackend = false, string? BackendId = null);

/// <summary>The answer of <c>localmodel.settings.read</c>, <c>.write</c> and <c>.reset</c>.</summary>
/// <param name="Id">The model.</param>
/// <param name="Settings">Every setting, in the order a page shows them.</param>
/// <param name="Arguments">The exact <c>llama-server</c> arguments these settings give, one per element.</param>
/// <param name="CommandLine">The same, as one Windows command line after the program's name.</param>
/// <param name="Fit">Whether it fits this PC with these settings.</param>
/// <param name="BackendId">The backend pinned to it; null for the default.</param>
public sealed record LocalSettingsBody(string Id, IReadOnlyList<SettingBody> Settings, IReadOnlyList<string> Arguments, string CommandLine, FitBody Fit, string? BackendId = null);

/// <summary>One setting of a model.</summary>
/// <param name="Key">Its key, such as <c>contextLength</c>.</param>
/// <param name="Label">Its name for a person.</param>
/// <param name="Explanation">What it does, in one plain line.</param>
/// <param name="Kind"><c>number</c>, <c>fraction</c>, <c>choice</c>, <c>switch</c> or <c>text</c>.</param>
/// <param name="Value">The value the owner chose; null when it follows the suggestion.</param>
/// <param name="Suggested">The suggestion for this model on this PC; null when there is none (llama.cpp's own default applies).</param>
/// <param name="Effective">What is used: the value, else the suggestion; null when llama.cpp's own default applies.</param>
/// <param name="Choices">The values a <c>choice</c> takes.</param>
/// <param name="Advanced">Whether a page shows it under Advanced.</param>
public sealed record SettingBody(string Key, string Label, string Explanation, string Kind, string? Value = null, string? Suggested = null, string? Effective = null, IReadOnlyList<string>? Choices = null, bool Advanced = false);
