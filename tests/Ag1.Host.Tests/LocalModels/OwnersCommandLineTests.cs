using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Backends;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// The owner's own <c>local-server.txt</c> (read on 2026-12-03, paths replaced by placeholders) has never met a server through the
/// harness: adopted into the library and built back with <see cref="LlamaArguments.Build"/>, every argument of it survives exactly
/// (order aside), and nothing is added: no publisher sampling, no flag a build might not know.
/// </summary>
public sealed class OwnersCommandLineTests : IDisposable
{
    /// <summary>The owner's arguments, as the file has them, the model's path a placeholder.</summary>
    private const string Owners =
        "--model \"{model}\" --alias Qwen3.6-35B-A3B-UD-Q4_K_XL --host 127.0.0.1 --port 8080 --flash-attn on --ctx-size 90000 --cache-type-k q8_0 --cache-type-v q8_0 --no-webui --jinja --parallel 1 --batch-size 256 --ubatch-size 128 --threads 12 --threads-batch 12 --n-gpu-layers 99 --n-cpu-moe 20 --kv-unified --fit off --prio 2 --reasoning-preserve";

    /// <summary>The short and other forms of a flag llama.cpp reads as the same flag, by the form the harness writes.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["-c"] = "--ctx-size",
        ["-ngl"] = "--n-gpu-layers",
        ["--gpu-layers"] = "--n-gpu-layers",
        ["-ncmoe"] = "--n-cpu-moe",
        ["-t"] = "--threads",
        ["-b"] = "--batch-size",
        ["-ub"] = "--ubatch-size",
        ["-fa"] = "--flash-attn",
        ["-ctk"] = "--cache-type-k",
        ["-ctv"] = "--cache-type-v",
    };

    private readonly string _root = TestManifest.CreateFolder("ag1s-owners-line-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void The_owners_arguments_survive_adoption_exactly_and_nothing_is_added()
    {
        (ModelLibrary library, ModelSettings settings, string model) = Adopt(Owners);
        LibraryModel adopted = Assert.Single(library.List());

        IReadOnlyList<string> built = settings.Arguments(adopted);

        Assert.Equal(Groups(WindowsCommandLine.Split(Owners.Replace("{model}", model, StringComparison.Ordinal))), Groups(built));
        Assert.True(library.SettingsOf(adopted.Entry.Id).Exact);
    }

    [Fact]
    public void A_library_adopted_before_exactness_was_recorded_adds_no_suggestion_either()
    {
        (ModelLibrary library, ModelSettings settings, _) = Adopt(Owners);
        LibraryModel adopted = Assert.Single(library.List());
        SavedSettings saved = library.SettingsOf(adopted.Entry.Id);
        library.SaveSettings(adopted.Entry.Id, saved with { Exact = null });

        IReadOnlyList<string> built = settings.Arguments(adopted);

        Assert.DoesNotContain("--temp", built, StringComparer.Ordinal);
        Assert.DoesNotContain("--top-k", built, StringComparer.Ordinal);
    }

    [Fact]
    public void A_change_on_the_page_keeps_the_rest_exact_and_a_reset_goes_back_to_the_suggestions()
    {
        (ModelLibrary library, ModelSettings settings, _) = Adopt(Owners);
        string id = Assert.Single(library.List()).Entry.Id;

        LocalSettingsBody changed = settings.Write(new LocalSettingsWriteBody(id, new Dictionary<string, string>(StringComparer.Ordinal) { [SettingCatalog.Context] = "65536" }));
        LocalSettingsBody reset = settings.Reset(id);

        Assert.Contains("65536", changed.Arguments, StringComparer.Ordinal);
        Assert.DoesNotContain("--temp", changed.Arguments, StringComparer.Ordinal);
        Assert.Contains("--temp", reset.Arguments, StringComparer.Ordinal);
        Assert.Equal(false, library.SettingsOf(id).Exact);
    }

    [Theory]
    [InlineData("-ngl auto -ctk q8_0 -ctv f16 --no-mmap --mlock -cmoe -fa")]
    [InlineData("--load-mode mmap+mlock --gpu-layers all -c 32768 --temp 0.70 --flash-attn ON")]
    [InlineData("--load-mode dio --ctx-size 32K -ctk q4_0 --mmap")]
    public void Any_flag_a_setting_cannot_say_exactly_is_kept_as_written(string arguments)
    {
        (ModelLibrary library, ModelSettings settings, string model) = Adopt(arguments);

        IReadOnlyList<string> built = settings.Arguments(Assert.Single(library.List()));

        IReadOnlyList<string> harness = ["--model", model, "--alias", "Qwen3.6-35B-A3B-UD-Q4_K_XL", "--host", "127.0.0.1", "--port", "8080", "--jinja", "--no-webui", "--parallel", "1"];
        Assert.Equal(Groups([.. harness, .. Normal(WindowsCommandLine.Split(arguments))]), Groups(built));
    }

    /// <summary>The load-mode forms a setting writes for itself, as the server reads them, so they compare as equal.</summary>
    private static IEnumerable<string> Normal(IReadOnlyList<string> arguments)
    {
        string text = WindowsCommandLine.Join(arguments);
        return WindowsCommandLine.Split(text.Replace("--no-mmap --mlock", "--load-mode mlock", StringComparison.Ordinal).Replace("--mmap", string.Empty, StringComparison.Ordinal));
    }

    /// <summary>Each flag with the words after it that are not flags, sorted: order between flags does not matter to the server.</summary>
    private static List<string> Groups(IEnumerable<string> arguments)
    {
        var groups = new List<string>();
        foreach (string argument in arguments)
        {
            if (argument.StartsWith('-') || groups.Count == 0)
            {
                groups.Add(Aliases.GetValueOrDefault(argument, argument));
            }
            else
            {
                groups[^1] += " " + argument;
            }
        }

        groups.Sort(StringComparer.Ordinal);
        return groups;
    }

    private (ModelLibrary Library, ModelSettings Settings, string Model) Adopt(string arguments)
    {
        string runtime = Directory.CreateDirectory(Path.Combine(_root, "runtime")).FullName;
        File.WriteAllText(Path.Combine(runtime, "llama-server.exe"), "x");
        string model = GgufBuilder.Model("qwen35moe", "Qwen3.6-35B-A3B", layers: 2, context: 262_144)
            .U32("qwen35moe.expert_count", 256)
            .U32("qwen35moe.expert_used_count", 8)
            .F32("general.sampling.temp", 1.0f)
            .F32("general.sampling.top_p", 0.95f)
            .U32("general.sampling.top_k", 20)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64, experts: 128)
            .Write(Path.Combine(_root, "models", "Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf"));
        string file = Path.Combine(_root, "desktop", "local-server.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string line = arguments.Contains("{model}", StringComparison.Ordinal) ? arguments.Replace("{model}", model, StringComparison.Ordinal) : $"--model \"{model}\" " + arguments;
        File.WriteAllLines(file, ["executable=" + Path.Combine(runtime, "llama-server.exe"), "arguments=" + line]);
        var library = new ModelLibrary(Path.Combine(_root, "local"), Path.Combine(_root, "downloads"), _time);
        var backends = new BackendStore(Path.Combine(_root, "local"), _time);
        Assert.True(LocalServerImport.Run(file, library, backends));
        var machine = new MachineSource(static () => LocalBench.OwnersPc, _time);
        return (library, new ModelSettings(library, machine, id => backends.Find(id) is not null), model);
    }
}
