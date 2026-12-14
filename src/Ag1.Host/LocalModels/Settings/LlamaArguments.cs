using System.Globalization;

namespace Ag1.Host.LocalModels.Settings;

/// <summary>
/// The exact <c>llama-server</c> arguments for a model and its settings: one pure function, so what a page shows, what the tests check
/// and what is started are the same list. The harness's own part comes first and never varies: the model (and its vision projector),
/// the name it is served by, this PC's loopback address and the port, the model's own chat template, no web page, one conversation at a
/// time. Then each setting that has a value, in page order; then the extra arguments as the owner typed them.
/// </summary>
internal static class LlamaArguments
{
    /// <summary>The port the server listens on: the one the provider catalog looks at for llama.cpp.</summary>
    public const int DefaultPort = 8080;

    /// <summary>What "every layer" is written as: more layers than any model has.</summary>
    public const string AllLayers = "999";

    /// <summary>llama.cpp's speculative decoding with the model's own multi-token-prediction head.</summary>
    public const string DraftMtp = "draft-mtp";

    /// <summary>The arguments for the model at <paramref name="modelPath"/> served as <paramref name="alias"/> with <paramref name="effective"/>.</summary>
    /// <param name="modelPath">The model file, or the first part of a split model.</param>
    /// <param name="projectorPath">Its vision projector; null for none.</param>
    /// <param name="alias">The name it is served by.</param>
    /// <param name="port">The port.</param>
    /// <param name="effective">Each setting's value as <see cref="SettingValues"/> keeps it, by key; a key that is absent is left to llama.cpp.</param>
    public static IReadOnlyList<string> Build(string modelPath, string? projectorPath, string alias, int port, IReadOnlyDictionary<string, string> effective)
    {
        ArgumentNullException.ThrowIfNull(effective);
        List<string> arguments = ["--model", modelPath];
        if (projectorPath is not null)
        {
            arguments.AddRange(["--mmproj", projectorPath]);
        }

        arguments.AddRange(["--alias", alias, "--host", "127.0.0.1", "--port", port.ToString(CultureInfo.InvariantCulture), "--jinja", "--no-webui", "--parallel", "1"]);
        Add(arguments, effective, SettingCatalog.Context, "--ctx-size");
        if (effective.TryGetValue(SettingCatalog.GpuLayers, out string? layers))
        {
            arguments.AddRange(["--n-gpu-layers", string.Equals(layers, SettingCatalog.All, StringComparison.Ordinal) ? AllLayers : layers]);
        }

        if (effective.TryGetValue(SettingCatalog.CpuMoe, out string? keptBack) && !string.Equals(keptBack, "0", StringComparison.Ordinal))
        {
            arguments.AddRange(["--n-cpu-moe", keptBack]);
        }

        Add(arguments, effective, SettingCatalog.Threads, "--threads");
        Add(arguments, effective, SettingCatalog.Batch, "--batch-size");
        Add(arguments, effective, SettingCatalog.UBatch, "--ubatch-size");
        Add(arguments, effective, SettingCatalog.Flash, "--flash-attn");
        if (effective.TryGetValue(SettingCatalog.KvCache, out string? cache))
        {
            arguments.AddRange(["--cache-type-k", cache, "--cache-type-v", cache]);
        }

        // llama.cpp's one load mode (b12606 and the owner's build have no --no-mmap or --mlock any more): named only when it differs
        // from the server's own default, mapped and not locked.
        bool unmapped = effective.TryGetValue(SettingCatalog.Mmap, out string? mapped) && string.Equals(mapped, "off", StringComparison.Ordinal);
        bool locked = effective.TryGetValue(SettingCatalog.Mlock, out string? kept) && string.Equals(kept, "on", StringComparison.Ordinal);
        if (unmapped || locked)
        {
            arguments.AddRange(["--load-mode", (unmapped, locked) switch { (true, false) => "none", (true, true) => "mlock", _ => "mmap+mlock" }]);
        }

        // A model with a per-layer word table (Qwen 4's engram): the table never goes to the graphics card, and is either read from disk
        // row by row as words need it or kept whole in system memory. Where it is read from does not change what is computed.
        if (effective.TryGetValue(SettingCatalog.TableOnDisk, out string? table))
        {
            arguments.AddRange(["--override-tensor", Gguf.GgufFacts.TableTensor + "=CPU", "--lazy-mode", string.Equals(table, "on", StringComparison.Ordinal) ? "on" : "off"]);
        }

        // The model's own draft head, only when the owner turns it on (D-P8-97): measured on Qwen 4 on 2026-12-04 with fixed-seed,
        // temperature-0 runs, it changed the answers far beyond rounding (a token the model alone gave 60.6 % fell to 41.5 %), so it is
        // never suggested: never more speed at the cost of intelligence.
        if (effective.TryGetValue(SettingCatalog.DraftHead, out string? draft) && string.Equals(draft, "on", StringComparison.Ordinal))
        {
            arguments.AddRange(["--spec-type", DraftMtp]);
        }

        Add(arguments, effective, SettingCatalog.Temperature, "--temp");
        Add(arguments, effective, SettingCatalog.TopP, "--top-p");
        Add(arguments, effective, SettingCatalog.TopK, "--top-k");
        Add(arguments, effective, SettingCatalog.MinP, "--min-p");
        if (effective.TryGetValue(SettingCatalog.Extra, out string? extra))
        {
            arguments.AddRange(WindowsCommandLine.Split(extra));
        }

        return arguments;
    }

    private static void Add(List<string> arguments, IReadOnlyDictionary<string, string> effective, string key, string flag)
    {
        if (effective.TryGetValue(key, out string? value))
        {
            arguments.AddRange([flag, value]);
        }
    }
}
