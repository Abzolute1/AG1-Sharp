using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.LocalModels.Backends;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.LocalModels.Sources;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Security.Windows.Machine;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 6 of the local-model brief (2026-12-03): llama.cpp from the official repository, the tested build pinned with its checksums by
/// default and the newest on request; the files chosen for this PC with the reason in one line; unpacked into a new backend folder that
/// never overwrites one, against a stand-in for GitHub.
/// </summary>
public sealed class LlamaDownloadTests : IDisposable
{
    private const long GiB = 1L << 30;
    private const string Listing = "https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=10";

    private readonly string _root = TestManifest.CreateFolder("ag1s-llama-");
    private readonly FakeReleaseServer _server = new();

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public async Task A_backend_that_cannot_be_registered_does_not_leave_a_phantom_default_and_can_be_resumed()
    {
        ServeLatest("b12939");
        (BackendStore store, DownloadEngine engine, LlamaMethods llama) = Compose();
        // Load the current registry before simulating a failure to replace it.
        Assert.Empty(store.List().Backends);
        string blocked = Directory.CreateDirectory(Path.Combine(_root, "local", "backends.json")).FullName;
        DownloadBody started = await llama.DownloadAsync(new LlamaRequestBody(Latest: true), TestContext.Current.CancellationToken);
        await engine.WhenSettledAsync(started.Id);

        DownloadBody failed = engine.Get(started.Id);
        Assert.Equal(DownloadStages.Failed, failed.Stage);
        Assert.True(failed.Resumable);
        Assert.Empty(store.List().Backends);
        Assert.Null(store.List().DefaultId);
        Assert.Empty(Directory.EnumerateDirectories(store.Root));
        int requests = _server.Requests.Count;
        Directory.Delete(blocked);

        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(requests, _server.Requests.Count);
        BackendEntry added = Assert.Single(store.List().Backends);
        Assert.Equal(added.Id, store.List().DefaultId);
        Assert.Equal(added.Folder, Assert.Single(Directory.EnumerateDirectories(store.Root)));
    }

    [Fact]
    public void The_tested_build_is_pinned_with_a_checksum_for_every_file()
    {
        LlamaRelease tested = LlamaReleases.Tested;

        Assert.Equal("b12606", tested.Tag);
        Assert.All(tested.Assets, static asset => Assert.Matches("^[0-9a-f]{64}$", asset.Sha256));
        Assert.All(tested.Assets, static asset => Assert.True(asset.Bytes > 0));
    }

    [Theory]
    [InlineData("32.0.16.1692", "CUDA 12", "llama-b12606-bin-win-cuda-12.4-x64.zip cudart-llama-bin-win-cuda-12.4-x64.zip", "CUDA 12.4 for your NVIDIA GeForce RTX 4080 (driver 616.92): the fastest build its driver runs.")]
    [InlineData("32.0.16.2045", "CUDA 13", "llama-b12606-bin-win-cuda-13.5-x64.zip cudart-llama-bin-win-cuda-13.5-x64.zip", "CUDA 13.5 for your NVIDIA GeForce RTX 4080 (driver 620.45): the fastest build for it.")]
    [InlineData("31.0.15.4000", "Vulkan", "llama-b12606-bin-win-vulkan-x64.zip", "Vulkan for your NVIDIA GeForce RTX 4080 (driver 540.00): its driver is older than CUDA 12.4 needs (551.61). Updating the driver allows the faster CUDA build.")]
    [InlineData(null, "CUDA 12", "llama-b12606-bin-win-cuda-12.4-x64.zip cudart-llama-bin-win-cuda-12.4-x64.zip", "CUDA 12.4 for your NVIDIA GeForce RTX 4080: the fastest build its driver runs.")]
    public void An_nvidia_card_gets_the_cuda_its_driver_runs_with_its_runtime(string? driver, string flavour, string files, string reason)
    {
        MachineFacts machine = LocalBench.OwnersPc with { Gpus = [new GpuFacts("NVIDIA GeForce RTX 4080", GpuFacts.Nvidia, 16 * GiB, 32 * GiB, driver)] };

        (IReadOnlyList<LlamaAsset> assets, string chosen, string why) = LlamaChoice.Choose(LlamaReleases.Tested, machine);

        Assert.Equal((flavour, files, reason), (chosen, string.Join(' ', assets.Select(static asset => asset.Name)), why));
    }

    [Fact]
    public void Other_cards_get_vulkan_and_a_pc_without_one_the_processor_build()
    {
        MachineFacts amd = LocalBench.OwnersPc with { Gpus = [new GpuFacts("AMD Radeon RX 7900 XTX", GpuFacts.Amd, 24 * GiB, 32 * GiB, null)] };
        MachineFacts none = LocalBench.OwnersPc with { Gpus = [new GpuFacts("Intel UHD Graphics", GpuFacts.Intel, 128L << 20, 8 * GiB, null)] };

        var radeon = LlamaChoice.Choose(LlamaReleases.Tested, amd);
        var processor = LlamaChoice.Choose(LlamaReleases.Tested, none);

        Assert.Equal(("Vulkan", "Vulkan runs on your AMD Radeon RX 7900 XTX with the driver it has."), (radeon.Flavour, radeon.Reason));
        Assert.Equal(("CPU", "llama-b12606-bin-win-cpu-x64.zip"), (processor.Flavour, Assert.Single(processor.Assets).Name));
    }

    [Fact]
    public async Task The_newest_build_is_downloaded_verified_and_unpacked_into_a_new_backend_that_never_overwrites_one()
    {
        ServeLatest("b12939");
        (BackendStore store, DownloadEngine engine, LlamaMethods llama) = Compose();

        DownloadBody first = await llama.DownloadAsync(new LlamaRequestBody(Latest: true), TestContext.Current.CancellationToken);
        await engine.WhenSettledAsync(first.Id);
        DownloadBody second = await llama.DownloadAsync(new LlamaRequestBody(Latest: true, Name: "Second copy", Description: "Same build again."), TestContext.Current.CancellationToken);
        await engine.WhenSettledAsync(second.Id);

        DownloadBody done = engine.Get(first.Id);
        Assert.Equal((DownloadStages.Ready, "llama.cpp b12939 (CUDA 12)", 2), (done.Stage, done.Title, done.FileCount));
        Assert.Equal("llama.cpp b12939 (CUDA 12) is ready and is the default backend.", done.Reason);
        (IReadOnlyList<BackendEntry> backends, string? defaultId) = store.List();
        Assert.Equal(2, backends.Count);
        Assert.Equal((backends[0].Id, backends[1].Id), (done.Result, engine.Get(second.Id).Result));
        Assert.Equal([Path.Combine(store.Root, "llama.cpp-b12939-cuda-12"), Path.Combine(store.Root, "llama.cpp-b12939-cuda-12-2")], backends.Select(static backend => backend.Folder), StringComparer.OrdinalIgnoreCase);
        Assert.All(backends, static backend => Assert.Equal((true, "b12939", "CUDA 12"), (backend.Owned, backend.Version, backend.Flavour)));
        Assert.Equal(("Second copy", "Same build again."), (backends[1].Name, backends[1].Description));
        Assert.Equal(backends[1].Id, defaultId);
        Assert.True(File.Exists(Path.Combine(backends[0].Folder, "llama-server.exe")));
        Assert.True(File.Exists(Path.Combine(backends[0].Folder, "cudart64_12.dll")));
        Assert.False(Directory.Exists(Path.Combine(engine.Staging, "llama.cpp-b12939-cuda-12")));
        Assert.All(_server.Requests.Skip(1), static request => Assert.StartsWith("https://", request.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_Arm_PC_plans_and_downloads_only_the_native_processor_build_even_when_x64_CUDA_is_listed()
    {
        ServeLatest("b12939");
        (BackendStore store, DownloadEngine engine, LlamaMethods llama) = Compose(Architecture.Arm64);
        var request = new LlamaRequestBody(Latest: true);
        LlamaPlanBody plan = await llama.PlanAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal("CPU", plan.Flavour);
        Assert.Equal("llama-b12939-bin-win-cpu-arm64.zip", Assert.Single(plan.Files));

        DownloadBody started = await llama.DownloadAsync(request, TestContext.Current.CancellationToken);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        BackendEntry backend = Assert.Single(store.List().Backends);
        Assert.Equal("CPU", backend.Flavour);
        string server = Path.Combine(backend.Folder, "llama-server.exe");
        Assert.Equal("arm64", await File.ReadAllTextAsync(server, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(_server.Requests, static request => request.Url.Contains("cuda", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_new_build_does_not_take_the_default_from_the_owners_own_build()
    {
        ServeLatest("b12939");
        (BackendStore store, DownloadEngine engine, LlamaMethods llama) = Compose();
        string own = Directory.CreateDirectory(Path.Combine(_root, "tuned")).FullName;
        await File.WriteAllTextAsync(Path.Combine(own, "llama-server.exe"), "x", TestContext.Current.CancellationToken);
        string ownId = store.Add(own, LocalServerImport.OwnName, null, makeDefault: true).Backend.Id;

        DownloadBody started = await llama.DownloadAsync(new LlamaRequestBody(Latest: true), TestContext.Current.CancellationToken);
        await engine.WhenSettledAsync(started.Id);

        DownloadBody done = engine.Get(started.Id);
        Assert.Equal("llama.cpp b12939 (CUDA 12) is ready; your own build stays the default.", done.Reason);
        Assert.Equal(ownId, store.List().DefaultId);
        Assert.Contains(store.List().Backends, backend => string.Equals(backend.Id, done.Result, StringComparison.Ordinal) && backend.Owned);
    }

    [Fact]
    public async Task An_archive_with_a_file_outside_its_folder_is_refused_and_nothing_is_kept()
    {
        ServeLatest("b12939", evil: true);
        (BackendStore store, DownloadEngine engine, LlamaMethods llama) = Compose();

        DownloadBody started = await llama.DownloadAsync(new LlamaRequestBody(Latest: true), TestContext.Current.CancellationToken);
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, false), (failed.Stage, failed.Resumable));
        Assert.Contains("has a file that would land outside its folder", failed.Reason, StringComparison.Ordinal);
        Assert.Empty(store.List().Backends);
        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")));
    }

    [Fact]
    public async Task When_github_will_not_say_the_owner_is_told_and_offered_the_tested_build()
    {
        _server.Fail(Listing, 403);
        (_, _, LlamaMethods llama) = Compose();

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => llama.PlanAsync(new LlamaRequestBody(Latest: true), TestContext.Current.CancellationToken));
        LlamaPlanBody tested = await llama.PlanAsync(new LlamaRequestBody(), TestContext.Current.CancellationToken);

        Assert.Equal(ErrorCodes.LocalDownloadFailed, refused.Code);
        Assert.Equal("GitHub answered 403 when asked for the newest llama.cpp; the tested build can be downloaded instead.", refused.Message);
        Assert.Equal(("b12606", true, "CUDA 12", 357_938_811L + 391_443_627L), (tested.Tag, tested.Tested, tested.Flavour, tested.Bytes));
    }

    /// <summary>A GitHub listing whose first release is not a build, then <paramref name="tag"/> with CUDA 12, its runtime and Arm64.</summary>
    private void ServeLatest(string tag, bool evil = false)
    {
        byte[] build = Zip(evil ? [("../../escaped.txt", "x")] : [("llama-server.exe", "server"), ("ggml-cuda.dll", "cuda"), ("ggml-base.dll", "base")]);
        byte[] runtime = Zip([("cudart64_12.dll", "runtime"), ("cublas64_12.dll", "blas")]);
        byte[] arm = Zip([("llama-server.exe", "arm64")]);
        string native = $"llama-{tag}-bin-win-cpu-arm64.zip";
        string main = $"llama-{tag}-bin-win-cuda-12.4-x64.zip";
        const string cudart = "cudart-llama-bin-win-cuda-12.4-x64.zip";
        _server.ServeText(Listing, $$"""
            [
              { "tag_name": "v1.1.0", "draft": false, "assets": [ { "name": "nightly-tag.txt", "size": 7 } ] },
              { "tag_name": "{{tag}}", "draft": false, "published_at": "2026-12-03T02:53:52Z", "assets": [
                { "name": "{{main}}", "size": {{build.Length}}, "digest": "sha256:{{Sha(build)}}" },
                { "name": "{{cudart}}", "size": {{runtime.Length}}, "digest": "sha256:{{Sha(runtime)}}" },
                { "name": "{{native}}", "size": {{arm.Length}}, "digest": "sha256:{{Sha(arm)}}" },
                { "name": "llama-{{tag}}-bin-macos-arm64.tar.gz", "size": 10 }
              ] }
            ]
            """);
        foreach ((string name, byte[] content) in new[] { (main, build), (cudart, runtime), (native, arm) })
        {
            string link = LlamaReleases.Url(tag, name);
            string signed = $"https://release-assets.githubusercontent.com/github-production-release-asset/{name}?sig=1";
            _server.Redirect(link, signed);
            _server.Serve(signed, content);
        }
    }

    private (BackendStore Store, DownloadEngine Engine, LlamaMethods Llama) Compose(Architecture osArchitecture = Architecture.X64)
    {
        string local = Path.Combine(_root, "local");
        var store = new BackendStore(local, TimeProvider.System);
        var engine = new DownloadEngine(local, _server, TimeProvider.System, static _ => long.MaxValue, static _ => { });
        engine.Register(LlamaFinisher.Kind, new LlamaFinisher(store));
        return (store, engine, new LlamaMethods(new LlamaReleases(_server), new MachineSource(static () => LocalBench.OwnersPc, TimeProvider.System), engine, osArchitecture));
    }

    private static byte[] Zip((string Name, string Text)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return stream.ToArray();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
