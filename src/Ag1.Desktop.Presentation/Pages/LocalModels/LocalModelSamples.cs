using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of local models, backends and downloads (LocalModels-v11's figures): a PC with a 24 GB graphics card, three
/// models of which one is too large for the card, two backends, one download at 42 % and the recommended list. The settings carry the
/// Host's own keys, labels and explanations.
/// </summary>
public static class LocalModelSamples
{
    private const long Gb = 1_000_000_000;

    /// <summary>This PC.</summary>
    public static MachineBody Machine { get; } = new(
        RamBytes: 64 * 1_073_741_824L,
        RamAvailableBytes: 41 * Gb,
        RamUsableBytes: 52 * Gb,
        PhysicalCores: 16,
        LogicalCores: 32,
        Gpus: [new GpuBody("NVIDIA GeForce RTX 4090", "NVIDIA", 24 * 1_073_741_824L, "616.92")],
        CpuName: "AMD Ryzen 9 7950X 16-Core Processor",
        GpuUsed: "NVIDIA GeForce RTX 4090",
        GpuUsableBytes: 23 * Gb);

    /// <summary>The library.</summary>
    public static IReadOnlyList<LocalModelBody> Models { get; } =
    [
        new("qwen36-35b", "Qwen 3.6 35B-A3B", @"C:\Users\Owner\Documents\models\Qwen3.6-35B-A3B-UD-Q4_K_M.gguf", [@"C:\Users\Owner\Documents\models\Qwen3.6-35B-A3B-UD-Q4_K_M.gguf"], 21_400_000_000, "added",
            Architecture: "qwen3moe", Parameters: 35_000_000_000, SizeLabel: "35B-A3B", Quantisation: "Q4_K_M", TrainedContext: 262_144, ChatTemplate: true, Experts: "256 experts, 8 used",
            Fit: new FitBody(FitVerdicts.Gpu, "Fits on the graphics card", new SuggestedBody(90_000, 41, 0, 2048, 512, 8, "q8_0", true), GpuBytes: 23_100_000_000, WeightsBytes: 21_400_000_000, KvBytes: 1_200_000_000, GpuUsableBytes: 23 * Gb, RamUsableBytes: 52 * Gb),
            BackendId: "tuned"),
        new("qwen36-27b", "Qwen 3.6 27B", @"C:\Users\Owner\Documents\models\Qwen3.6-27B-Q5_K_M.gguf", [@"C:\Users\Owner\Documents\models\Qwen3.6-27B-Q5_K_M.gguf"], 19_800_000_000, "folder",
            Architecture: "qwen3", Parameters: 27_000_000_000, SizeLabel: "27B", Quantisation: "Q5_K_M", TrainedContext: 131_072, ChatTemplate: true,
            Fit: new FitBody(FitVerdicts.Gpu, "Fits on the graphics card", new SuggestedBody(32_768, 65, 0, 2048, 512, 8, "f16", true), GpuBytes: 22_000_000_000, WeightsBytes: 19_800_000_000, GpuUsableBytes: 23 * Gb, RamUsableBytes: 52 * Gb)),
        new("llama4-70b", "Llama 4 70B", @"C:\Users\Owner\Documents\models\Llama-4-70B-Q4_K_M.gguf", [@"C:\Users\Owner\Documents\models\Llama-4-70B-Q4_K_M.gguf"], 42_500_000_000, "downloaded",
            Architecture: "llama", Parameters: 70_000_000_000, SizeLabel: "70B", Quantisation: "Q4_K_M", TrainedContext: 131_072, ChatTemplate: true,
            Fit: new FitBody(FitVerdicts.Partial, "Too large for the graphics card: 18 GB would run on the processor, much slower", new SuggestedBody(16_384, 44, 0, 2048, 512, 16, "q8_0", true), GpuBytes: 23 * Gb, CpuBytes: 18 * Gb, WeightsBytes: 42_500_000_000, GpuUsableBytes: 23 * Gb, RamUsableBytes: 52 * Gb)),
    ];

    /// <summary>The backends.</summary>
    public static BackendListBody Backends { get; } = new(
        [
            new BackendBody("b12606", "llama.cpp b12606", @"C:\Users\Owner\AG1 Sharp\backends\b12606-cuda12", Owned: true, Present: true, IsDefault: true, PinnedModels: [], AddedUtc: new DateTimeOffset(2026, 12, 2, 21, 4, 0, TimeSpan.Zero), Description: "The tested build", Version: "b12606", Flavour: "CUDA 12"),
            new BackendBody("tuned", "my tuned build", @"C:\llama\tuned", Owned: false, Present: true, IsDefault: false, PinnedModels: ["Qwen 3.6 35B-A3B"], AddedUtc: new DateTimeOffset(2026, 11, 15, 9, 30, 0, TimeSpan.Zero), Description: "Built with the owner's own flags", Version: "b6123", Flavour: "CUDA 12"),
        ],
        DefaultId: "b12606");

    /// <summary>The download in progress.</summary>
    public static DownloadBody Downloading { get; } = new("dl-gemma", "model", "Gemma 4 12B Q4_K_M", DownloadStages.Downloading, 3_120_000_000, 41_800_000, 1, 1, BytesTotal: 7_400_000_000, SecondsLeft: 102);

    /// <summary>The recommended models.</summary>
    public static HuggingFaceCatalogBody Catalog { get; } = new(
        [
            new HuggingFaceModelBody("qwen3-8b-q4", "Qwen3 8B", "Qwen/Qwen3-8B-GGUF", "Qwen3-8B-Q4_K_M.gguf", 5_030_000_000, "Qwen", new FitBody(FitVerdicts.Gpu, "Fits on the graphics card"), "Q4_K_M", "Apache 2.0", "Fast all-rounder; good at code and tool use."),
            new HuggingFaceModelBody("gemma4-12b-q4", "Gemma 4 12B", "google/gemma-4-12b-it-GGUF", "gemma-4-12b-it-Q4_K_M.gguf", 7_400_000_000, "Google", new FitBody(FitVerdicts.Gpu, "Fits on the graphics card"), "Q4_K_M", "Gemma terms of use", "Careful writer, sees images too."),
            new HuggingFaceModelBody("qwen36-35b-q4", "Qwen 3.6 35B-A3B", "Qwen/Qwen3.6-35B-A3B-GGUF", "Qwen3.6-35B-A3B-Q4_K_M.gguf", 21_400_000_000, "Qwen", new FitBody(FitVerdicts.Gpu, "Fits on the graphics card"), "Q4_K_M", "Apache 2.0", "The strongest that fits a 24 GB card; quick for its size.", InLibrary: true),
            new HuggingFaceModelBody("llama4-70b-q4", "Llama 4 70B", "meta-llama/Llama-4-70B-GGUF", "Llama-4-70B-Q4_K_M.gguf", 42_500_000_000, "Meta", new FitBody(FitVerdicts.Partial, "Too large for the graphics card: 18 GB would run on the processor, much slower"), "Q4_K_M", "Llama 4 Community Licence", "Large and thorough; slow on one card."),
        ],
        @"C:\Users\Owner\Documents\models");

    /// <summary>A model's settings, as the Host reads them, with the suggestion of its fit.</summary>
    public static LocalSettingsBody SettingsOf(LocalModelBody model)
    {
        ArgumentNullException.ThrowIfNull(model);
        SuggestedBody suggested = model.Fit?.Suggested ?? new SuggestedBody(8_192, 0, 0, 2048, 512, 8, "f16", true);
        static string N(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SettingBody[] settings =
        [
            new("contextLength", "Context length", "How many tokens of the conversation the model can see at once. Longer needs more memory.", "number", Suggested: N(suggested.ContextLength), Effective: N(suggested.ContextLength)),
            new("gpuLayers", "Layers on the graphics card", "How many of the model's layers run on the graphics card: more is faster; the rest run on the processor. \"all\" puts every layer there.", "number", Suggested: N(suggested.GpuLayers), Effective: N(suggested.GpuLayers)),
            new("cpuMoeLayers", "Expert layers kept in system memory", "For a mixture-of-experts model: how many layers keep their experts in system memory, which frees graphics memory at some cost in speed.", "number", Suggested: N(suggested.CpuMoeLayers), Effective: N(suggested.CpuMoeLayers)),
            new("threads", "Processor threads", "How many processor threads work on what runs on the processor. Usually the number of physical cores.", "number", Suggested: N(suggested.Threads), Effective: N(suggested.Threads)),
            new("batchSize", "Batch size", "How many tokens of a prompt are read in one step. Larger reads long prompts faster and needs more memory.", "number", Suggested: N(suggested.BatchSize), Effective: N(suggested.BatchSize)),
            new("flashAttention", "Flash attention", "A faster way to compute attention that also saves memory. Leave it on unless the model misbehaves.", "choice", Suggested: "on", Effective: "on", Choices: ["on", "off", "auto"]),
            new("kvCacheType", "Conversation memory precision", "How precisely the model keeps the conversation in memory. q8_0 fits about twice as much in the same memory with a small loss; q4_0 four times, with more loss.", "choice", Suggested: suggested.KvCacheType, Effective: suggested.KvCacheType, Choices: ["f16", "q8_0", "q4_0"]),
            new("temperature", "Temperature", "How adventurous the answers are: lower is more focused and repeatable, higher more varied.", "fraction", Suggested: "0.6", Effective: "0.6"),
            new("ubatchSize", "Micro-batch size", "How many tokens the graphics card works on at once inside a batch. Larger is faster on long prompts and needs more graphics memory.", "number", Suggested: N(suggested.UBatchSize), Effective: N(suggested.UBatchSize), Advanced: true),
            new("mmap", "Read the model as needed", "Maps the model file into memory instead of copying it first: it starts faster and Windows can share the memory.", "switch", Suggested: "on", Effective: "on", Choices: ["on", "off"], Advanced: true),
            new("extraArguments", "Extra arguments", "Anything else to give llama-server, as you would type it. The model, the address and the port are set for you.", "text", Advanced: true),
        ];
        string[] arguments = ["-c", N(suggested.ContextLength), "-ngl", N(suggested.GpuLayers), "-t", N(suggested.Threads), "-fa", "on"];
        return new LocalSettingsBody(model.Id, settings, arguments, string.Join(' ', arguments), model.Fit ?? new FitBody(FitVerdicts.Unknown, "Not known"), model.BackendId);
    }

    /// <summary>Gives <paramref name="calls"/> every answer of local models, backends and downloads.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        LocalModelBody Find(string id) => Models.FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.Ordinal)) ?? throw new HostCallException("AG1-LOCAL-001", "That model is not in the library");

        // The model the server starts with, as the Host keeps it (D-P8-97): none chosen at first, so the first that can run.
        string? chosen = null;
        LocalModelListBody Library()
        {
            string? starts = chosen is not null && LocalLaunchPlans.CanRun(Find(chosen)) ? chosen : Models.FirstOrDefault(LocalLaunchPlans.CanRun)?.Id;
            return new LocalModelListBody(Models, [@"C:\Users\Owner\Documents\models"], @"C:\Users\Owner\Documents\models", Machine, new LocalStartBody(chosen, starts, chosen is not null && !string.Equals(starts, chosen, StringComparison.Ordinal) ? "it is too large for this PC" : null));
        }

        LocalModelListBody Choose(string? id)
        {
            chosen = id is null ? null : Find(id).Id;
            return Library();
        }

        _ = calls
            .On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => Library())
            .On<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, body => Choose(body.Id))
            .On<EmptyBody, MachineBody>(LocalMethods.Machine, _ => Machine)
            .On<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsRead, body => SettingsOf(Find(body.Id)))
            .On<LocalSettingsWriteBody, LocalSettingsBody>(LocalMethods.SettingsWrite, body => SettingsOf(Find(body.Id)))
            .On<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsReset, body => SettingsOf(Find(body.Id)))
            .On<LocalModelRefBody, LocalModelListBody>(LocalMethods.ModelRemove, _ => Library())
            .On<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, body => Models[0] with { Path = body.Path ?? Models[0].Path })
            .On<LocalPathBody, LocalModelListBody>(LocalMethods.ModelScan, _ => Library())
            .On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => Backends)
            .On<BackendChangeBody, BackendListBody>(LocalMethods.BackendRename, _ => Backends)
            .On<BackendChangeBody, BackendListBody>(LocalMethods.BackendDescribe, _ => Backends)
            .On<BackendChangeBody, BackendListBody>(LocalMethods.BackendSetDefault, _ => Backends)
            .On<BackendRemoveBody, BackendListBody>(LocalMethods.BackendRemove, _ => Backends)
            .On<LlamaRequestBody, LlamaPlanBody>(LocalMethods.LlamaPlan, body => body.Latest
                ? new LlamaPlanBody("b12688", Tested: false, "CUDA 12", "Your NVIDIA driver 616.92 runs CUDA 12 builds; this is GitHub's newest, not yet tested with this release.", ["llama-b12688-bin-win-cuda-12.4-x64.zip", "cudart-llama-bin-win-cuda-12.4-x64.zip"], 612_000_000)
                : new LlamaPlanBody("b12606", Tested: true, "CUDA 12", "Your NVIDIA driver 616.92 runs CUDA 12 builds, the fastest choice for this graphics card.", ["llama-b12606-bin-win-cuda-12.4-x64.zip", "cudart-llama-bin-win-cuda-12.4-x64.zip"], 598_000_000))
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([Downloading]))
            .On<DownloadRefBody, DownloadBody>(LocalMethods.DownloadCancel, _ => Downloading with { Stage = DownloadStages.Stopped, BytesPerSecond = 0, SecondsLeft = null, Resumable = true })
            .On<DownloadRefBody, DownloadBody>(LocalMethods.DownloadResume, _ => Downloading)
            .On<DownloadRefBody, DownloadListBody>(LocalMethods.DownloadDiscard, _ => new DownloadListBody([]))
            .On<EmptyBody, HuggingFaceCatalogBody>(LocalMethods.HuggingFaceCatalog, _ => Catalog)
            .On<HuggingFaceRefBody, HuggingFaceResolvedBody>(LocalMethods.HuggingFaceResolve, _ => new HuggingFaceResolvedBody("Qwen/Qwen3-8B-GGUF", [Catalog.Models[0], Catalog.Models[0] with { Id = "Qwen/Qwen3-8B-GGUF/Qwen3-8B-Q8_0.gguf", File = "Qwen3-8B-Q8_0.gguf", Quantisation = "Q8_0", Bytes = 8_710_000_000 }], "Apache 2.0"))
            .On<HuggingFaceDownloadBody, DownloadBody>(LocalMethods.HuggingFaceDownload, _ => Downloading);
    }
}
