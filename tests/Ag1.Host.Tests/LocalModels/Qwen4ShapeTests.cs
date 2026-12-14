using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Backends;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// A model shaped like Qwen 4 (2026-12-04): two parts in its own folder, the second holding only its per-layer word table, a vision
/// projector beside them, a built-in draft head, and add-on files (a more precise table, a separate draft head) that are not models.
/// It is one entry of the library, started with its projector and its table kept off the graphics card and read from disk, with its card's
/// sampling; the owner's Qwen 3.6 beside it keeps the exact command line it is started with today, the preserved fallback.
/// </summary>
public sealed class Qwen4ShapeTests : IDisposable
{
    /// <summary>The owner's <c>local-server.txt</c> arguments (read on 2026-12-03, its layers as the running server had them on 2026-12-04: 999), the model's path a placeholder.</summary>
    private const string OwnersFile =
        "--model \"{model}\" --alias Qwen3.6-35B-A3B-UD-Q4_K_XL --host 127.0.0.1 --port 8080 --flash-attn on --ctx-size 90000 --cache-type-k q8_0 --cache-type-v q8_0 --no-webui --jinja --parallel 1 --batch-size 256 --ubatch-size 128 --threads 12 --threads-batch 12 --n-gpu-layers 999 --n-cpu-moe 20 --kv-unified --fit off --prio 2 --reasoning-preserve";

    /// <summary>What the installed app starts Qwen 3.6 with, as the running server showed it on 2026-12-04, after the model's path.</summary>
    private const string RunningLine =
        "--alias Qwen3.6-35B-A3B-UD-Q4_K_XL --host 127.0.0.1 --port 8080 --jinja --no-webui --parallel 1 --ctx-size 90000 --n-gpu-layers 999 --n-cpu-moe 20 --threads 12 --batch-size 256 --ubatch-size 128 --flash-attn on --cache-type-k q8_0 --cache-type-v q8_0 --threads-batch 12 --kv-unified --fit off --prio 2 --reasoning-preserve";

    private readonly string _root = TestManifest.CreateFolder("ag1s-qwen4-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 6, 0, 0, TimeSpan.Zero));

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void A_split_model_in_its_own_folder_is_one_entry_with_its_projector_and_its_add_ons_are_never_models()
    {
        (ModelLibrary library, _, string old, string qwen4) = Compose();
        string folder = Path.GetDirectoryName(qwen4)!;

        IReadOnlyList<LibraryModel> scanned = library.Scan(Path.GetDirectoryName(old));

        Assert.Equal([old, qwen4], scanned.Select(static model => model.Entry.Path).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        LibraryModel found = Assert.Single(scanned, model => string.Equals(model.Entry.Path, qwen4, StringComparison.Ordinal));
        Assert.Equal(2, found.Parts.Count);
        Assert.Equal(Path.Combine(folder, "mmproj-BF16.gguf"), found.Projector);
        Assert.True(found.Facts is { HasTable: true, HasDraftHead: true, IsAddOn: false });
        Assert.Null(Assert.Single(scanned, model => string.Equals(model.Entry.Path, old, StringComparison.Ordinal)).Projector);
        Assert.Equal(qwen4, library.Add(Path.Combine(folder, "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf")).Entry.Path);
        foreach (string addOn in new[] { "Qwen4-35B-A3B-engram-Q8_0.gguf", "mtp-Qwen4-35B-A3B-Q8_0.gguf", "mmproj-BF16.gguf" })
        {
            Ag1Exception refused = Assert.Throws<Ag1Exception>(() => library.Add(Path.Combine(folder, addOn)));
            Assert.Equal(ErrorCodes.LocalModelUnreadable, refused.Code);
        }

        Assert.Equal(2, library.List().Count);
    }

    [Fact]
    public void Qwen4_starts_with_its_projector_its_table_read_from_disk_and_its_cards_sampling_and_its_draft_head_only_when_chosen()
    {
        (ModelLibrary library, ModelSettings settings, _, string qwen4) = Compose();
        string id = library.Add(qwen4).Entry.Id;
        string projector = Path.Combine(Path.GetDirectoryName(qwen4)!, "mmproj-BF16.gguf");

        LocalSettingsBody suggested = settings.Read(id);
        LocalSettingsBody chosen = settings.Write(new LocalSettingsWriteBody(id, new Dictionary<string, string>(StringComparer.Ordinal) { [SettingCatalog.DraftHead] = "on", [SettingCatalog.TableOnDisk] = "off" }));

        Assert.Contains(suggested.Settings, static setting => setting.Key is SettingCatalog.TableOnDisk or SettingCatalog.DraftHead);
        Assert.Equal(["--model", qwen4, "--mmproj", projector], suggested.Arguments.Take(4), StringComparer.Ordinal);
        Assert.True(Follows(suggested.Arguments, "--override-tensor", "per_layer_token_embd=CPU", "--lazy-mode", "on"));
        Assert.DoesNotContain("--spec-type", suggested.Arguments, StringComparer.Ordinal);
        Assert.True(Follows(suggested.Arguments, "--temp", "1", "--top-p", "0.95", "--top-k", "20", "--min-p", "0"));
        Assert.True(Follows(chosen.Arguments, "--override-tensor", "per_layer_token_embd=CPU", "--lazy-mode", "off", "--spec-type", "draft-mtp"));
    }

    [Fact]
    public void Qwen4_is_suggested_the_cards_sampling_where_its_file_is_silent_the_whole_batch_where_it_fits_and_never_the_draft_head()
    {
        (ModelLibrary library, ModelSettings settings, _, _) = Compose();

        // Like the owner's real file (read on 2026-12-04): it says some of the card's values and not min-p.
        string partial = GgufBuilder.Model("qwen4exp", "Qwen4-35B-A3B", layers: 2, context: 1_048_576)
            .U32("qwen4exp.expert_count", 256)
            .U32("qwen4exp.expert_used_count", 8)
            .U32("qwen4exp.nextn_predict_layers", 1)
            .F32("general.sampling.temp", 1f)
            .U32("general.sampling.top_k", 20)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64, experts: 128)
            .Write(Path.Combine(_root, "other", "Qwen4-sampling.gguf"));
        LocalSettingsBody suggested = settings.Read(library.Add(partial).Entry.Id);
        SettingBody Setting(string key) => Assert.Single(suggested.Settings, setting => string.Equals(setting.Key, key, StringComparison.Ordinal));

        Assert.True(Follows(suggested.Arguments, "--temp", "1", "--top-p", "0.95", "--top-k", "20", "--min-p", "0"));

        // The tiny model fits with room to spare: the micro-batch is the batch, as measured faster on Qwen 4 for little memory.
        Assert.Equal(("2048", "2048"), (Setting(SettingCatalog.Batch).Suggested, Setting(SettingCatalog.UBatch).Suggested));
        Assert.True(Follows(suggested.Arguments, "--batch-size", "2048", "--ubatch-size", "2048"));

        // The draft head changed Qwen 4's answers when measured: it is suggested off and its line no longer says otherwise.
        SettingBody draft = Setting(SettingCatalog.DraftHead);
        Assert.Equal(("off", "off"), (draft.Suggested, draft.Effective));
        Assert.DoesNotContain("answers are the same", draft.Explanation, StringComparison.Ordinal);
        Assert.Contains("the answers were not the same as without it", draft.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("--spec-type", suggested.Arguments, StringComparer.Ordinal);
    }

    [Fact]
    public void The_owners_Qwen36_keeps_its_exact_command_line_byte_for_byte_beside_Qwen4()
    {
        (ModelLibrary library, ModelSettings settings, string old, _) = Compose();
        library.Scan(Path.GetDirectoryName(old));
        LibraryModel model = Assert.Single(library.List(), model => string.Equals(model.Entry.Path, old, StringComparison.Ordinal));

        IReadOnlyList<string> built = settings.Arguments(model);

        Assert.Equal(WindowsCommandLine.Join(["--model", old]) + " " + RunningLine, WindowsCommandLine.Join(built));
        Assert.Equal(["--model", old, .. WindowsCommandLine.Split(RunningLine)], built, StringComparer.Ordinal);
        Assert.DoesNotContain(settings.Read(model.Entry.Id).Settings, static setting => setting.Key is SettingCatalog.TableOnDisk or SettingCatalog.DraftHead);
        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => settings.Write(new LocalSettingsWriteBody(model.Entry.Id, new Dictionary<string, string>(StringComparer.Ordinal) { [SettingCatalog.TableOnDisk] = "on" })));
        Assert.Equal(ErrorCodes.LocalSettingInvalid, refused.Code);
    }

    /// <summary>Whether <paramref name="expected"/> appears in <paramref name="arguments"/> as one run.</summary>
    private static bool Follows(IReadOnlyList<string> arguments, params string[] expected)
    {
        for (int start = 0; start + expected.Length <= arguments.Count; start++)
        {
            if (arguments.Skip(start).Take(expected.Length).SequenceEqual(expected, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The owner's Qwen 3.6, adopted from <c>local-server.txt</c>, in a models folder that also holds a Qwen 4 folder: its two parts, its
    /// projector, a more precise word table and a separate draft head.
    /// </summary>
    private (ModelLibrary Library, ModelSettings Settings, string Old, string Qwen4) Compose()
    {
        string models = Path.Combine(_root, "models");
        string old = GgufBuilder.Model("qwen35moe", "Qwen3.6-35B-A3B", layers: 2, context: 262_144)
            .U32("qwen35moe.expert_count", 256)
            .U32("qwen35moe.expert_used_count", 8)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64, experts: 128)
            .Write(Path.Combine(models, "Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf"));
        string folder = Path.Combine(models, "Qwen4-35B-A3B-UD-Q4_K_XL");
        string qwen4 = GgufBuilder.Model("qwen4exp", "Qwen4-35B-A3B", layers: 2, context: 1_048_576)
            .U32("qwen4exp.expert_count", 256)
            .U32("qwen4exp.expert_used_count", 8)
            .U32("qwen4exp.nextn_predict_layers", 1)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64, experts: 128)
            .Write(Path.Combine(folder, "Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf"));
        new GgufBuilder().Text("general.architecture", "qwen4exp").Tensor("per_layer_token_embd.weight", [64, 20], 128)
            .Write(Path.Combine(folder, "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"));
        new GgufBuilder().Text("general.architecture", "clip").Text("general.type", "mmproj").Tensor("v.patch_embd.weight", [16, 16], 64)
            .Write(Path.Combine(folder, "mmproj-BF16.gguf"));
        new GgufBuilder().Text("general.architecture", "qwen4exp_ple").Tensor("per_layer_token_embd.weight", [64, 20], 256)
            .Write(Path.Combine(folder, "Qwen4-35B-A3B-engram-Q8_0.gguf"));
        new GgufBuilder().Text("general.architecture", "qwen4exp").Tensor("blk.2.nextn.eh_proj.weight", [64, 64], 64)
            .Write(Path.Combine(folder, "mtp-Qwen4-35B-A3B-Q8_0.gguf"));

        string runtime = Directory.CreateDirectory(Path.Combine(_root, "runtime")).FullName;
        File.WriteAllText(Path.Combine(runtime, "llama-server.exe"), "x");
        string file = Path.Combine(_root, "desktop", "local-server.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, ["executable=" + Path.Combine(runtime, "llama-server.exe"), "arguments=" + OwnersFile.Replace("{model}", old, StringComparison.Ordinal)]);
        var library = new ModelLibrary(Path.Combine(_root, "local"), Path.Combine(_root, "downloads"), _time);
        var backends = new BackendStore(Path.Combine(_root, "local"), _time);
        Assert.True(LocalServerImport.Run(file, library, backends));
        var machine = new MachineSource(static () => LocalBench.OwnersPc, _time);
        return (library, new ModelSettings(library, machine, id => backends.Find(id) is not null), old, qwen4);
    }
}
