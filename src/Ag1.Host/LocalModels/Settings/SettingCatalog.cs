namespace Ag1.Host.LocalModels.Settings;

/// <summary>
/// The settings of a local model, in the order a page shows them, each with one plain line of what it does (the LM Studio lesson: a
/// newcomer sees what a knob is for before turning it). The harness sets the model, the address, the port and the chat template itself.
/// </summary>
internal static class SettingCatalog
{
    public const string Context = "contextLength";
    public const string GpuLayers = "gpuLayers";
    public const string CpuMoe = "cpuMoeLayers";
    public const string Threads = "threads";
    public const string Batch = "batchSize";
    public const string UBatch = "ubatchSize";
    public const string Flash = "flashAttention";
    public const string KvCache = "kvCacheType";
    public const string Mmap = "mmap";
    public const string Mlock = "mlock";
    public const string TableOnDisk = "tableOnDisk";
    public const string DraftHead = "draftHead";
    public const string Temperature = "temperature";
    public const string TopP = "topP";
    public const string TopK = "topK";
    public const string MinP = "minP";
    public const string Extra = "extraArguments";

    /// <summary>The word for every layer on the graphics card.</summary>
    public const string All = "all";

    private static readonly string[] OnOff = ["on", "off"];

    /// <summary>Every setting, in page order.</summary>
    public static IReadOnlyList<SettingDefinition> Every { get; } =
    [
        new(Context, "Context length", "How many tokens of the conversation the model can see at once. Longer needs more memory.", "number", 256, 2_097_152, null, false, ["-c", "--ctx-size"]),
        new(GpuLayers, "Layers on the graphics card", "How many of the model's layers run on the graphics card: more is faster; the rest run on the processor. \"all\" puts every layer there.", "number", 0, 999, null, false, ["-ngl", "--n-gpu-layers", "--gpu-layers"]),
        new(CpuMoe, "Expert layers kept in system memory", "For a mixture-of-experts model: how many layers keep their experts in system memory, which frees graphics memory at some cost in speed.", "number", 0, 999, null, false, ["-ncmoe", "--n-cpu-moe", "-cmoe", "--cpu-moe"]),
        new(Threads, "Processor threads", "How many processor threads work on what runs on the processor. Usually the number of physical cores.", "number", 1, 512, null, false, ["-t", "--threads"]),
        new(Batch, "Batch size", "How many tokens of a prompt are read in one step. Larger reads long prompts faster and needs more memory.", "number", 32, 65_536, null, false, ["-b", "--batch-size"]),
        new(UBatch, "Micro-batch size", "How many tokens the graphics card works on at once inside a batch. Larger is faster on long prompts and needs more graphics memory.", "number", 32, 65_536, null, true, ["-ub", "--ubatch-size"]),
        new(Flash, "Flash attention", "A faster way to compute attention that also saves memory. Leave it on unless the model misbehaves.", "choice", 0, 0, ["on", "off", "auto"], false, ["-fa", "--flash-attn"]),
        new(KvCache, "Conversation memory precision", "How precisely the model keeps the conversation in memory. q8_0 fits about twice as much in the same memory with a small loss; q4_0 four times, with more loss.", "choice", 0, 0, ["f16", "q8_0", "q4_0"], false, ["-ctk", "--cache-type-k", "-ctv", "--cache-type-v"]),
        new(Mmap, "Read the model as needed", "Maps the model file into memory instead of copying it first: it starts faster and Windows can share the memory.", "switch", 0, 0, OnOff, true, ["--mmap", "--no-mmap", "-lm", "--load-mode"]),
        new(Mlock, "Keep the model in memory", "Stops Windows from paging the model out. Answers can be steadier, but the memory cannot be used by anything else.", "switch", 0, 0, OnOff, true, ["--mlock"]),
        new(TableOnDisk, "Read the word table from disk", "For a model with a per-layer word table, such as Qwen 4: the table stays on disk and only the rows a word needs are read, so it takes no graphics memory and little system memory. The answers are the same either way.", "switch", 0, 0, OnOff, true, ["-lzm", "--lazy-mode"]),
        new(DraftHead, "Draft ahead with the model's own head", "For a model with a built-in draft head: it guesses a few words ahead and the model checks the guesses. It can be faster, but when it was measured on Qwen 4 the answers were not the same as without it, so it stays off unless you turn it on.", "switch", 0, 0, OnOff, true, ["--spec-type"]),
        new(Temperature, "Temperature", "How adventurous the answers are: lower is more focused and repeatable, higher more varied.", "fraction", 0, 5, null, false, ["--temp"]),
        new(TopP, "Top P", "Only the most likely words that together make up this share of the chance are considered.", "fraction", 0, 1, null, true, ["--top-p"]),
        new(TopK, "Top K", "Only this many of the most likely words are considered at each step. 0 turns it off.", "number", 0, 1_000, null, true, ["--top-k"]),
        new(MinP, "Min P", "Words less likely than this share of the most likely one are left out.", "fraction", 0, 1, null, true, ["--min-p"]),
        new(Extra, "Extra arguments", "Anything else to give llama-server, as you would type it. The model, the address and the port are set for you.", "text", 0, 0, null, true, []),
    ];

    /// <summary>
    /// The flags the harness sets itself and extra arguments may never carry: the model, the vision projector, the name it is served
    /// by, the address and port (the server listens on this PC only), and keys or certificates.
    /// </summary>
    public static IReadOnlyList<string> HarnessFlags { get; } =
    [
        "-m", "--model", "-mu", "--model-url", "-hf", "-hfr", "--hf-repo", "-hff", "--hf-file", "-hfv", "--hf-repo-v", "-hft", "--hf-token",
        "-dr", "--docker-repo", "--mmproj", "-mm", "--mmproj-url", "-mmu", "--alias", "-a", "--host", "--port", "--path", "--api-key",
        "--api-key-file", "--ssl-key-file", "--ssl-cert-file", "--jinja", "--no-jinja", "--webui", "--no-webui", "-np", "--parallel",
    ];

    /// <summary>The setting of <paramref name="key"/>, or null.</summary>
    public static SettingDefinition? Find(string key) => Every.FirstOrDefault(definition => string.Equals(definition.Key, key, StringComparison.Ordinal));
}
