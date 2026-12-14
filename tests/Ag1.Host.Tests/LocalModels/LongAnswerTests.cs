using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Kernel;
using Ag1.Testing.Manifest;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// The answer ceiling of a local Qwen 4 (row D-P8-105): a served model that is, by its full path, the library's file of a <c>qwen4*</c>
/// model may answer up to min(65,536, window / 2) tokens, and its profile says so; any other local model keeps the limit it had, and so
/// does every shipped profile. The servers here are scripted: nothing is contacted.
/// </summary>
public sealed class LongAnswerTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-longanswers-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 6, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Theory]
    [InlineData(262_144, 65_536)]
    [InlineData(131_072, 65_536)]
    [InlineData(100_000, 50_000)]
    public async Task A_qwen4_model_answers_up_to_65536_tokens_or_half_its_window(int window, int limit)
    {
        (ModelLibrary library, string qwen4, _) = Compose();

        ProviderProfile profile = await ProfileAsync(qwen4, window, file => PublisherSampling.IsQwen4(library, file));

        Assert.Equal((limit, (int?)65_536), (profile.MaxOutputTokens, profile.OutputCeiling));
        Assert.Equal(limit, KernelOptions.OutputLimitOf(profile));
        Assert.Equal(limit, HostProvider.Create(profile, ScriptedEgress.Serving([]), TimeProvider.System).OptionsFrom(new KernelOptions(new byte[32])).MaxOutputTokens);
    }

    [Fact]
    public async Task A_model_that_is_not_qwen4_keeps_the_limit_it_had()
    {
        (ModelLibrary library, string qwen4, string qwen36) = Compose();

        ProviderProfile other = await ProfileAsync(qwen36, 262_144, file => PublisherSampling.IsQwen4(library, file));
        ProviderProfile unasked = await ProfileAsync(qwen4, 262_144, longAnswersOf: null);

        foreach (ProviderProfile profile in (ProviderProfile[])[other, unasked])
        {
            Assert.Null(profile.OutputCeiling);
            Assert.True(KernelOptions.OutputLimitOf(profile) <= KernelOptions.UsualOutputCeiling, $"{profile.Model}: {KernelOptions.OutputLimitOf(profile)}");
        }

        Assert.False(PublisherSampling.IsQwen4(library, qwen36));
        Assert.False(PublisherSampling.IsQwen4(library, Path.GetFileName(qwen4)));
    }

    [Fact]
    public void Every_shipped_profile_keeps_its_limit_under_the_raised_ceiling()
    {
        Assert.Equal((65_536, 32_768), (KernelOptions.MaxOutputTokensCeiling, KernelOptions.UsualOutputCeiling));
        foreach (ProviderProfile profile in (ProviderProfile[])[ProviderProfile.LocalDefault, ProviderProfile.AnthropicDefault])
        {
            Assert.Null(profile.OutputCeiling);
            Assert.Equal(Math.Min(profile.MaxOutputTokens, 32_768), KernelOptions.OutputLimitOf(profile));
        }
    }

    /// <summary>The profile of the one model a scripted llama.cpp serves from <paramref name="modelFile"/> with a window of <paramref name="window"/>.</summary>
    private static async Task<ProviderProfile> ProfileAsync(string modelFile, int window, Func<string, bool>? longAnswersOf)
    {
        string props = "{\"default_generation_settings\":{\"n_ctx\":" + window.ToString(System.Globalization.CultureInfo.InvariantCulture) + "},\"model_path\":\"" + System.Text.Json.JsonEncodedText.Encode(modelFile) + "\"}";
        var egress = new ScriptedEgress((request, _) => Task.FromResult(ScriptedEgress.Response(
            new MemoryStream(Encoding.UTF8.GetBytes(string.Equals(request.Uri.AbsolutePath, "/props", StringComparison.Ordinal) ? props : """{"data":[{"id":"Qwen4-35B-A3B"}]}""")), contentType: "application/json")));
        CatalogLocalServer llama = ShippedCatalog.Shipped.Local.Servers.Single(static server => string.Equals(server.Kind, "llamacpp", StringComparison.Ordinal));
        var detector = new LocalDetector(egress, TimeProvider.System, [new LocalCandidate(llama, "http://127.0.0.1:9932", 9932)]);
        await using var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-longanswers-never-written")), new NoSecrets(), egress, TimeProvider.System, detector, [], readLists: false)
        {
            LongAnswersOf = longAnswersOf,
        };
        await directory.RefreshAsync([], force: true, Ct);

        Assert.All(egress.Sent, static sent => Assert.Equal("GET", sent.Method));
        ProviderView local = Assert.Single(directory.Snapshot().Providers, static view => string.Equals(view.Kind, ProviderWords.Local, StringComparison.Ordinal));
        return Assert.Single(local.Models).Profile!;
    }

    private (ModelLibrary Library, string Qwen4, string Qwen36) Compose()
    {
        string models = Path.Combine(_root, "models");
        string qwen4 = GgufBuilder.Model("qwen4exp", "Qwen4-35B-A3B", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64)
            .Write(Path.Combine(models, "Qwen4-35B-A3B-UD-Q4_K_XL.gguf"));
        string qwen36 = GgufBuilder.Model("qwen35moe", "Qwen3.6-35B-A3B", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64)
            .Write(Path.Combine(models, "Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf"));
        var library = new ModelLibrary(Path.Combine(_root, "local"), Path.Combine(_root, "downloads"), _time);
        library.Add(qwen4);
        library.Add(qwen36);
        return (library, qwen4, qwen36);
    }

    /// <summary>A vault that holds nothing.</summary>
    private sealed class NoSecrets : Ag1.Domain.Ports.ISecretStore
    {
        public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => throw new InvalidOperationException("nothing is stored");

        public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("00000000");

        public ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(SecretStatus.Absent);

        public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(false);
    }
}
