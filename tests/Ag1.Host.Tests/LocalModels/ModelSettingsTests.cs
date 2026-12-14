using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 3 of the local-model brief (2026-12-03): each setting carries a plain explanation and its suggestion for this model on this PC;
/// the owner's values are saved by the model's identity and change the arguments; a reset goes back to the suggestions and keeps the
/// pinned backend.
/// </summary>
public sealed class ModelSettingsTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-settings-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 4, 0, 0, TimeSpan.Zero));

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void A_mixture_of_experts_model_shows_every_setting_with_its_suggestion_and_the_publishers_sampling()
    {
        (ModelLibrary library, ModelSettings settings) = Compose();
        string id = library.Add(Moe().Write(Path.Combine(_root, "models", "Moe-Q4_K_M.gguf"))).Entry.Id;

        LocalSettingsBody read = settings.Read(id);

        // Every setting but the two of a model with a word table or a draft head, which this one has not (Qwen4ShapeTests).
        Assert.Equal(SettingCatalog.Every.Select(static setting => setting.Key).Where(static key => key is not (SettingCatalog.TableOnDisk or SettingCatalog.DraftHead)), read.Settings.Select(static setting => setting.Key), StringComparer.Ordinal);
        Assert.All(read.Settings, static setting => Assert.Null(setting.Value));
        Assert.Equal(("all", "0", "12", "on", "f16", "0.6", "20"), (Suggested(read, SettingCatalog.GpuLayers), Suggested(read, SettingCatalog.CpuMoe), Suggested(read, SettingCatalog.Threads), Suggested(read, SettingCatalog.Flash), Suggested(read, SettingCatalog.KvCache), Suggested(read, SettingCatalog.Temperature), Suggested(read, SettingCatalog.TopK)));
        Assert.Equal("8192", Suggested(read, SettingCatalog.Context));
        Assert.Equal(FitVerdicts.Gpu, read.Fit.Verdict);
        Assert.Contains("--n-gpu-layers", read.Arguments, StringComparer.Ordinal);
        Assert.DoesNotContain("--n-cpu-moe", read.Arguments, StringComparer.Ordinal);
        Assert.StartsWith("--model ", read.CommandLine, StringComparison.Ordinal);
    }

    [Fact]
    public void A_dense_model_has_no_experts_setting()
    {
        (ModelLibrary library, ModelSettings settings) = Compose();
        string id = library.Add(Dense().Write(Path.Combine(_root, "models", "Dense-Q8_0.gguf"))).Entry.Id;

        Assert.DoesNotContain(settings.Read(id).Settings, static setting => string.Equals(setting.Key, SettingCatalog.CpuMoe, StringComparison.Ordinal));
        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => settings.Write(new LocalSettingsWriteBody(id, new Dictionary<string, string>(StringComparer.Ordinal) { [SettingCatalog.CpuMoe] = "4" })));
        Assert.Equal(ErrorCodes.LocalSettingInvalid, refused.Code);
        Assert.StartsWith("'cpuMoeLayers' is not a setting of this model.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_owners_values_are_saved_change_the_arguments_and_survive_a_new_library_but_a_reset_keeps_only_the_backend()
    {
        (ModelLibrary library, ModelSettings settings) = Compose(backends: ["tuned"]);
        string id = library.Add(Moe().Write(Path.Combine(_root, "models", "Moe-Q4_K_M.gguf"))).Entry.Id;

        LocalSettingsBody written = settings.Write(new LocalSettingsWriteBody(
            id,
            new Dictionary<string, string>(StringComparer.Ordinal) { [SettingCatalog.Context] = "16K", [SettingCatalog.CpuMoe] = "1", [SettingCatalog.KvCache] = "q8_0", [SettingCatalog.Extra] = "--kv-unified" },
            PinBackend: true,
            BackendId: "tuned"));
        (_, ModelSettings again) = Compose(backends: ["tuned"]);
        LocalSettingsBody reread = again.Read(id);
        LocalSettingsBody cleared = settings.Write(new LocalSettingsWriteBody(id, new Dictionary<string, string>(StringComparer.Ordinal) { [SettingCatalog.Extra] = string.Empty }));
        LocalSettingsBody reset = settings.Reset(id);

        Assert.Equal(("16384", "16384"), (Setting(written, SettingCatalog.Context).Value, Setting(written, SettingCatalog.Context).Effective));
        Assert.Equal("8192", Setting(written, SettingCatalog.Context).Suggested);
        Assert.Equal("tuned", written.BackendId);
        Assert.Equal(["--ctx-size", "16384"], written.Arguments.SkipWhile(static argument => !string.Equals(argument, "--ctx-size", StringComparison.Ordinal)).Take(2), StringComparer.Ordinal);
        Assert.Equal(["--n-cpu-moe", "1"], written.Arguments.SkipWhile(static argument => !string.Equals(argument, "--n-cpu-moe", StringComparison.Ordinal)).Take(2), StringComparer.Ordinal);
        Assert.Equal("--kv-unified", written.Arguments[^1]);
        Assert.Equal(written.Arguments, reread.Arguments, StringComparer.Ordinal);
        Assert.Null(Setting(cleared, SettingCatalog.Extra).Value);
        Assert.All(reset.Settings, static setting => Assert.Null(setting.Value));
        Assert.Equal("tuned", reset.BackendId);
    }

    [Fact]
    public void Pinning_a_backend_that_does_not_exist_is_refused()
    {
        (ModelLibrary library, ModelSettings settings) = Compose();
        string id = library.Add(Dense().Write(Path.Combine(_root, "models", "Dense-Q8_0.gguf"))).Entry.Id;

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => settings.Write(new LocalSettingsWriteBody(id, new Dictionary<string, string>(StringComparer.Ordinal), PinBackend: true, BackendId: "nowhere")));

        Assert.Equal(ErrorCodes.LocalBackendRefused, refused.Code);
    }

    private static SettingBody Setting(LocalSettingsBody body, string key) => body.Settings.Single(setting => string.Equals(setting.Key, key, StringComparison.Ordinal));

    private static string? Suggested(LocalSettingsBody body, string key) => Setting(body, key).Suggested;

    private static GgufBuilder Moe() => GgufBuilder.Model("qwen3moe", "Moe", layers: 2, context: 8_192)
        .U32("qwen3moe.expert_count", 8)
        .U32("qwen3moe.expert_used_count", 2)
        .F32("general.sampling.temp", 0.6f)
        .U32("general.sampling.top_k", 20)
        .Tensor("token_embd.weight", [64, 10], 64)
        .Layers(2, bytes: 64, experts: 128);

    private static GgufBuilder Dense() => GgufBuilder.Model("llama", "Dense", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64);

    private (ModelLibrary Library, ModelSettings Settings) Compose(string[]? backends = null)
    {
        var library = new ModelLibrary(Path.Combine(_root, "local"), Path.Combine(_root, "downloads"), _time);
        var machine = new MachineSource(static () => LocalBench.OwnersPc, _time);
        return (library, new ModelSettings(library, machine, id => backends?.Contains(id, StringComparer.Ordinal) == true));
    }
}
