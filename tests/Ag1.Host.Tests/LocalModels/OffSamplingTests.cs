using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Qwen 4's no-reasoning sampling (2026-12-04, D-P8-94): the Host knows a served model's family only when the file the server names is,
/// by its full path, one of a library model's files, and the header of that model says <c>qwen4*</c>. Then the local profile's Off
/// carries the card's non-thinking values, temperature 0.7, top-p 0.8 and top-k 20, and no presence penalty; any other model, a path
/// that is not full, or a file the library does not have, carries none. The servers here are scripted: nothing is contacted.
/// </summary>
public sealed class OffSamplingTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-offsampling-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 6, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void The_cards_values_sit_beside_the_thinking_values_and_carry_no_presence_penalty()
    {
        Assert.Equal(new WireSampling(0.7, 0.8, 20), PublisherSampling.Qwen4NonThinking);
        Assert.Equal((1.0, 0.95, 20L, 0.0), PublisherSampling.Qwen4Thinking);
        Assert.Null(PublisherSampling.Qwen4NonThinking.Check());
    }

    [Fact]
    public void Only_a_library_model_of_the_qwen4_family_named_by_its_full_path_has_them()
    {
        (ModelLibrary library, string qwen4, string qwen36) = Compose();

        Assert.Equal(PublisherSampling.Qwen4NonThinking, PublisherSampling.OffOf(library, qwen4));
        Assert.Equal(PublisherSampling.Qwen4NonThinking, PublisherSampling.OffOf(library, qwen4.ToUpperInvariant()));
        Assert.Null(PublisherSampling.OffOf(library, qwen36));
        Assert.Null(PublisherSampling.OffOf(library, Path.GetFileName(qwen4)));
        Assert.Null(PublisherSampling.OffOf(library, Path.Combine(_root, "elsewhere", Path.GetFileName(qwen4))));
        Assert.Null(PublisherSampling.OffOf(library, "\\\\?\\"));
    }

    [Fact]
    public async Task The_local_profile_s_off_carries_them_only_for_the_qwen4_file()
    {
        (ModelLibrary library, string qwen4, string qwen36) = Compose();

        ReasoningWire known = await WireAsync(qwen4, file => PublisherSampling.OffOf(library, file));
        ReasoningWire other = await WireAsync(qwen36, file => PublisherSampling.OffOf(library, file));
        ReasoningWire unasked = await WireAsync(qwen4, samplingOf: null);

        Assert.Equal(["none", "low", "high", "xhigh"], known.Levels);
        Assert.Equal("off", known.OffWord);
        Assert.Equal(PublisherSampling.Qwen4NonThinking, known.OffSampling);
        Assert.Equal(PublisherSampling.Qwen4NonThinking, known.SamplingFor("none"));
        Assert.Null(known.SamplingFor("high"));
        Assert.Equal("off", other.OffWord);
        Assert.Null(other.OffSampling);
        Assert.Null(unasked.OffSampling);
    }

    /// <summary>The wire of the one model a scripted llama.cpp serves, its template taking off and its file <paramref name="modelFile"/>.</summary>
    private static async Task<ReasoningWire> WireAsync(string modelFile, Func<string, WireSampling?>? samplingOf)
    {
        string props = "{\"default_generation_settings\":{\"n_ctx\":131072},\"model_path\":" + "\"" + System.Text.Json.JsonEncodedText.Encode(modelFile) + "\""
            + ",\"chat_template\":\"{% if reasoning_effort not in ('xhigh', 'high', 'low', 'off') %}{{ raise_exception('no') }}{% endif %}\""
            + ",\"chat_template_caps\":{\"reasoning_effort_levels\":[\"low\",\"high\",\"xhigh\"]}}";
        var egress = new ScriptedEgress((request, _) => Task.FromResult(ScriptedEgress.Response(
            new MemoryStream(Encoding.UTF8.GetBytes(string.Equals(request.Uri.AbsolutePath, "/props", StringComparison.Ordinal) ? props : """{"data":[{"id":"Qwen4-35B-A3B"}]}""")), contentType: "application/json")));
        CatalogLocalServer llama = ShippedCatalog.Shipped.Local.Servers.Single(static server => string.Equals(server.Kind, "llamacpp", StringComparison.Ordinal));
        var detector = new LocalDetector(egress, TimeProvider.System, [new LocalCandidate(llama, "http://127.0.0.1:9931", 9931)]);
        await using var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-offsampling-never-written")), new NoSecrets(), egress, TimeProvider.System, detector, [], readLists: false)
        {
            OffSamplingOf = samplingOf,
        };
        await directory.RefreshAsync([], force: true, Ct);

        Assert.All(egress.Sent, static sent => Assert.Equal("GET", sent.Method));
        ProviderView local = Assert.Single(directory.Snapshot().Providers, static view => string.Equals(view.Kind, ProviderWords.Local, StringComparison.Ordinal));
        return Assert.Single(local.Models).Profile!.Reasoning!;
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
