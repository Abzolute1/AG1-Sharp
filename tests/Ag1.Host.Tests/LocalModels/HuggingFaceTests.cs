using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Sources;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Security.Windows.Machine;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 7 of the local-model brief (2026-12-03): the recommended models with size, quantisation, licence and their fit on this PC known
/// before any download; a model named by a pasted link or <c>owner/name</c>; no gated model; a download verified against the SHA-256
/// Hugging Face lists and added to the library, against a stand-in for Hugging Face.
/// </summary>
public sealed class HuggingFaceTests : IDisposable
{
    private const long GiB = 1L << 30;
    private const string Repository = "Example/Tiny-GGUF";

    private readonly string _root = TestManifest.CreateFolder("ag1s-hf-");
    private readonly FakeReleaseServer _server = new();

    public void Dispose() => TestManifest.DeleteFolder(_root);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_recommended_model_is_from_its_publisher_with_a_size_a_checksum_and_a_licence()
    {
        IReadOnlyList<HfCatalogEntry> models = HuggingFaceMethods.Recommended;

        Assert.InRange(models.Count, 5, 12);
        Assert.Equal(models.Count, models.Select(static model => model.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(models, static model =>
        {
            Assert.Equal(model.Repository, HfReference.Parse(model.Repository + "/" + model.File).Repository);
            Assert.EndsWith(".gguf", model.File, StringComparison.Ordinal);
            Assert.Matches("^[0-9a-f]{64}$", model.Sha256);
            Assert.True(model.Bytes > 1_000_000_000);
            Assert.False(string.IsNullOrWhiteSpace(model.Licence));
            Assert.EndsWith(".", model.Summary, StringComparison.Ordinal);
            Assert.True(model.Shape.Layers > 0 && model.Shape.Context > 0 && model.Shape.KvHeads > 0);
        });
    }

    [Fact]
    public void The_fit_of_each_recommended_model_is_known_before_its_download()
    {
        MachineFacts small = new(8 * GiB, 4 * GiB, "Small CPU", 4, 8, []);
        (_, _, HuggingFaceMethods owners) = Compose(LocalBench.OwnersPc);
        (_, _, HuggingFaceMethods tiny) = Compose(small);

        HuggingFaceCatalogBody onOwners = owners.Catalog();
        HuggingFaceCatalogBody onTiny = tiny.Catalog();

        Assert.Equal(FitVerdicts.Gpu, Model(onOwners, "qwen3-8b").Fit.Verdict);
        Assert.Equal(FitVerdicts.Partial, Model(onOwners, "qwen3-30b-a3b").Fit.Verdict);
        Assert.True(Model(onOwners, "qwen3-30b-a3b").Fit.Suggested!.CpuMoeLayers > 0);
        Assert.Equal(FitVerdicts.TooLarge, Model(onTiny, "devstral-small-2507").Fit.Verdict);
        Assert.StartsWith("Too large for this PC", Model(onTiny, "devstral-small-2507").Fit.Words, StringComparison.Ordinal);
        Assert.Equal((FitVerdicts.Cpu, 8_192), (Model(onTiny, "qwen3-4b").Fit.Verdict, Model(onTiny, "qwen3-4b").Fit.Suggested!.ContextLength));
        Assert.All(onOwners.Models, static model => Assert.False(model.InLibrary));
        Assert.Equal(Path.Combine(_root, "models"), onOwners.Folder);
    }

    [Theory]
    [InlineData("https://huggingface.co/Qwen/Qwen3-8B-GGUF/blob/main/Qwen3-8B-Q4_K_M.gguf", "Qwen/Qwen3-8B-GGUF", "Qwen3-8B-Q4_K_M.gguf", null)]
    [InlineData("hf.co/Qwen/Qwen3-8B-GGUF/resolve/main/sub/Qwen3-8B-Q8_0.gguf?download=true", "Qwen/Qwen3-8B-GGUF", "sub/Qwen3-8B-Q8_0.gguf", null)]
    [InlineData("  Qwen/Qwen3-8B-GGUF  ", "Qwen/Qwen3-8B-GGUF", null, null)]
    [InlineData("https://huggingface.co/Qwen/Qwen3-8B-GGUF", "Qwen/Qwen3-8B-GGUF", null, null)]
    [InlineData("Qwen/Qwen3-8B-GGUF:Q4_K_M", "Qwen/Qwen3-8B-GGUF", null, "Q4_K_M")]
    [InlineData("mistralai/Devstral-Small-2507_gguf/Devstral-Small-2507-Q4_K_M.gguf", "mistralai/Devstral-Small-2507_gguf", "Devstral-Small-2507-Q4_K_M.gguf", null)]
    public void A_pasted_reference_is_read_the_ways_people_copy_it(string pasted, string repository, string? file, string? quantisation) =>
        Assert.Equal(new HfReference(repository, file, quantisation), HfReference.Parse(pasted));

    [Theory]
    [InlineData("Qwen3-8B")]
    [InlineData("Qwen/../etc")]
    [InlineData("https://huggingface.co/Qwen/Qwen3-8B-GGUF/blob/dev/Qwen3-8B-Q4_K_M.gguf")]
    [InlineData("Qwen/Qwen3-8B-GGUF/README.md")]
    public void Anything_else_is_refused_with_what_to_paste(string pasted) =>
        Assert.Equal(ErrorCodes.LocalDownloadRefused, Assert.Throws<Ag1Exception>(() => HfReference.Parse(pasted)).Code);

    [Fact]
    public async Task A_repository_lists_its_models_once_each_with_a_fit_by_size_and_a_gated_one_is_refused()
    {
        ServeRepository(Tiny());
        _server.ServeText($"{HuggingFaceHub.Origin}/api/models/Example/Gated", """{ "gated": "manual", "private": false }""");
        (_, _, HuggingFaceMethods hub) = Compose(LocalBench.OwnersPc);

        HuggingFaceResolvedBody resolved = await hub.ResolveAsync($"https://huggingface.co/{Repository}", Ct);
        Ag1Exception gated = await Assert.ThrowsAsync<Ag1Exception>(() => hub.ResolveAsync("Example/Gated", Ct));
        Ag1Exception missing = await Assert.ThrowsAsync<Ag1Exception>(() => hub.ResolveAsync("Example/Nothing", Ct));

        Assert.Equal(("apache-2.0", 2), (resolved.Licence, resolved.Files.Count));
        Assert.Equal(["Big-Q8_0-00001-of-00002.gguf", "Tiny-Q4_K_M.gguf"], resolved.Files.Select(static file => file.File), StringComparer.Ordinal);
        Assert.Equal(3_000_000_000L + 2_000_000_000L, resolved.Files[0].Bytes);
        Assert.Equal(FitVerdicts.Unknown, resolved.Files[1].Fit.Verdict);
        Assert.StartsWith("Cannot estimate exactly before the download: its weights take", resolved.Files[1].Fit.Words, StringComparison.Ordinal);
        Assert.Equal("Example/Gated is gated: its publisher asks people to sign in and accept terms first. Only models anyone may download are offered.", gated.Message);
        Assert.Equal(ErrorCodes.LocalDownloadRefused, missing.Code);
    }

    [Fact]
    public async Task A_pasted_model_is_fetched_from_the_file_servers_verified_and_added_to_the_library()
    {
        byte[] tiny = Tiny();
        ServeRepository(tiny);
        (ModelLibrary library, DownloadEngine engine, HuggingFaceMethods hub) = Compose(LocalBench.OwnersPc);

        DownloadBody started = await hub.DownloadAsync(new HuggingFaceDownloadBody(Reference: $"{Repository}:Q4_K_M"), Ct);
        await engine.WhenSettledAsync(started.Id);
        DownloadBody done = engine.Get(started.Id);

        string file = Path.Combine(_root, "models", "Tiny-Q4_K_M.gguf");
        Assert.Equal(DownloadStages.Ready, done.Stage);
        Assert.Equal((file, $"Tiny is in the library: {file}."), (done.Result, done.Reason));
        Assert.Equal(tiny, await File.ReadAllBytesAsync(file, Ct));
        LibraryModel added = Assert.Single(library.List());
        Assert.Equal((file, "downloaded"), (added.Entry.Path, added.Entry.Source));
        Assert.Contains(_server.Requests, static request => request.Url.StartsWith("https://cas-bridge.xethub.hf.co/", StringComparison.Ordinal));

        DownloadBody again = await hub.DownloadAsync(new HuggingFaceDownloadBody(Reference: $"{Repository}/Tiny-Q4_K_M.gguf"), Ct);
        await engine.WhenSettledAsync(again.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(again.Id).Stage);
        Assert.Single(library.List());
    }

    [Fact]
    public async Task An_unrelated_file_of_the_same_name_and_length_is_not_imported_or_replaced()
    {
        byte[] published = Tiny();
        ServeRepository(published);
        (ModelLibrary library, DownloadEngine engine, HuggingFaceMethods hub) = Compose(LocalBench.OwnersPc);
        byte[] existing = [.. published];
        existing[^1] ^= 1;
        string directory = Directory.CreateDirectory(library.DownloadFolder).FullName;
        string path = Path.Combine(directory, "Tiny-Q4_K_M.gguf");
        await File.WriteAllBytesAsync(path, existing, Ct);
        DownloadBody started = await hub.DownloadAsync(new HuggingFaceDownloadBody(Reference: $"{Repository}:Q4_K_M"), Ct);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.Empty(library.List());
        Assert.Equal(existing, await File.ReadAllBytesAsync(path, Ct));
    }

    [Fact]
    public async Task A_recommended_model_is_checked_against_the_size_its_list_carries_and_nothing_wrong_is_kept()
    {
        HfCatalogEntry entry = HuggingFaceMethods.Recommended[0];
        _server.Serve(HuggingFaceHub.Url(entry.Repository, entry.File), Tiny());
        (_, DownloadEngine engine, HuggingFaceMethods hub) = Compose(LocalBench.OwnersPc, freeSpace: long.MaxValue);

        DownloadBody started = await hub.DownloadAsync(new HuggingFaceDownloadBody(CatalogId: entry.Id), Ct);
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        // The stand-in serves other bytes than the size the list carries: nothing wrong is kept.
        Assert.Equal(DownloadStages.Failed, failed.Stage);
        Assert.False(File.Exists(Path.Combine(_root, "models", entry.File)));
        Assert.False(File.Exists(Path.Combine(_root, "models", entry.File + ".part")));
    }

    [Fact]
    public async Task A_repository_with_several_models_asks_which_one()
    {
        ServeRepository(Tiny());
        (_, _, HuggingFaceMethods hub) = Compose(LocalBench.OwnersPc);

        Ag1Exception which = await Assert.ThrowsAsync<Ag1Exception>(() => hub.DownloadAsync(new HuggingFaceDownloadBody(Reference: Repository), Ct));

        Assert.Equal($"{Repository} has several models: Big-Q8_0-00001-of-00002.gguf, Tiny-Q4_K_M.gguf. Name one, such as {Repository}/Big-Q8_0-00001-of-00002.gguf.", which.Message);
    }

    private static HuggingFaceModelBody Model(HuggingFaceCatalogBody catalog, string id) => catalog.Models.Single(model => string.Equals(model.Id, id, StringComparison.Ordinal));

    private static byte[] Tiny() => GgufBuilder.Model("llama", "Tiny", layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64).Build();

    /// <summary>The repository: open, Apache 2.0, a small model, a split one, a projector; its file redirected to the file servers.</summary>
    private void ServeRepository(byte[] tiny)
    {
        _server.ServeText($"{HuggingFaceHub.Origin}/api/models/{Repository}", """{ "id": "Example/Tiny-GGUF", "gated": false, "private": false, "cardData": { "license": "apache-2.0" } }""");
        string sha = Convert.ToHexStringLower(SHA256.HashData(tiny));
        _server.ServeText($"{HuggingFaceHub.Origin}/api/models/{Repository}/tree/main?recursive=true", $$"""
            [
              { "type": "file", "path": "README.md", "size": 100 },
              { "type": "file", "path": "Tiny-Q4_K_M.gguf", "size": {{tiny.Length}}, "lfs": { "oid": "{{sha}}", "size": {{tiny.Length}} } },
              { "type": "file", "path": "Big-Q8_0-00001-of-00002.gguf", "size": 3000000000, "lfs": { "oid": "{{new string('a', 64)}}" } },
              { "type": "file", "path": "Big-Q8_0-00002-of-00002.gguf", "size": 2000000000, "lfs": { "oid": "{{new string('b', 64)}}" } },
              { "type": "file", "path": "mmproj-Tiny-F16.gguf", "size": 1000 },
              { "type": "directory", "path": "extra" }
            ]
            """);
        string signed = "https://cas-bridge.xethub.hf.co/xet-bridge-us/tiny?signature=1";
        _server.Redirect(HuggingFaceHub.Url(Repository, "Tiny-Q4_K_M.gguf"), signed);
        _server.Serve(signed, tiny);
    }

    private (ModelLibrary Library, DownloadEngine Engine, HuggingFaceMethods Hub) Compose(MachineFacts machine, long freeSpace = long.MaxValue)
    {
        string local = Path.Combine(_root, "local");
        var library = new ModelLibrary(local, Path.Combine(_root, "models"), TimeProvider.System);
        var engine = new DownloadEngine(local, _server, TimeProvider.System, _ => freeSpace, static _ => { });
        engine.Register(ModelFinisher.Kind, new ModelFinisher(library));
        return (library, engine, new HuggingFaceMethods(new HuggingFaceHub(_server), library, new MachineSource(() => machine, TimeProvider.System), engine));
    }
}
