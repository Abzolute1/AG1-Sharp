using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// The owner's first open of the installed app (2026-12-03): a data folder with his <c>local-server.txt</c>, no provider key, sessions
/// already there, and the server not running. <c>host.status {setup: true}</c> answered "no model ready, none available", because the
/// built-in local profile counted only when a server answered and the library was read only at the first local-model call. A model on
/// this PC that can be started is an available model: the file is adopted when setup is read, the model is the default of new
/// sessions and of a session that has none, and it is named as a person reads it.
/// </summary>
public sealed class LocalModelReadyTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-local-ready-");

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public async Task An_owners_local_server_file_makes_its_model_ready_before_its_server_runs()
    {
        string file = OwnersFolder(withServer: true);
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc, DownloadFolder: Path.Combine(_root, "downloads"), LocalServerFile: file));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, null);

        HostSetupBody setup = (await SetupAsync(owner)).Setup!;
        ModelListBody listed = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(session.SessionId));

        Assert.Equal((true, "local", 1), (setup.ModelReady, setup.DefaultModel, setup.ModelsAvailable));
        Assert.Empty(setup.LocalServers);
        Assert.Equal("local", listed.InUse);
        ModelInfoBody local = Assert.Single(listed.Models!, static model => model.Available);
        Assert.Equal(("local", "Qwen 3.6 35B-A3B", "UD-Q4_K_XL", "local-llamacpp-8080"), (local.Id, local.DisplayName, local.Variant, local.Provider));
        Assert.Null(local.Vision);
    }

    [Fact]
    public async Task A_model_with_a_vision_projector_beside_it_is_reported_as_one_that_takes_images()
    {
        string file = OwnersFolder(withServer: true, withProjector: true);
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc, DownloadFolder: Path.Combine(_root, "downloads"), LocalServerFile: file));
        TestClient owner = await bench.ConnectAsync();

        ModelListBody listed = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());

        ModelInfoBody local = Assert.Single(listed.Models!, static model => model.Available);
        Assert.Equal(("local", true), (local.Id, local.Vision));
    }

    [Fact]
    public async Task A_model_whose_server_program_is_missing_is_not_counted_as_ready()
    {
        string file = OwnersFolder(withServer: false);
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc, DownloadFolder: Path.Combine(_root, "downloads"), LocalServerFile: file));
        TestClient owner = await bench.ConnectAsync();

        HostSetupBody setup = (await SetupAsync(owner)).Setup!;

        Assert.Equal((false, null, 0), (setup.ModelReady, setup.DefaultModel, setup.ModelsAvailable));
    }

    [Fact]
    public async Task A_session_whose_saved_model_no_longer_exists_stays_unbound_until_the_owner_chooses_a_replacement()
    {
        string file = OwnersFolder(withServer: true);
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc, DownloadFolder: Path.Combine(_root, "downloads"), LocalServerFile: file));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        await owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, new ModelAddBody("gone", ModelProtocols.OpenAiCompat, new Uri("http://127.0.0.1:9"), "gone-model", 32_768, 4_096, ModelNetworks.Local));
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("gone", session.SessionId));

        await owner.CallAsync<ModelRemoveBody, ModelListBody>(UiMethods.ModelRemove, new ModelRemoveBody("gone"));
        ModelListBody listed = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(session.SessionId));

        Assert.Null(listed.InUse);
        Assert.Contains("choose a model", listed.Problem, StringComparison.Ordinal);
        ModelListBody restored = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("local", session.SessionId));
        Assert.Equal("local", restored.InUse);
    }

    [Theory]
    [InlineData("Qwen3.6-35B-A3B", "Qwen 3.6 35B-A3B")]
    [InlineData("Qwen3.6-27B", "Qwen 3.6 27B")]
    [InlineData("Llama-3.1-8B-Instruct", "Llama 3.1 8B-Instruct")]
    [InlineData("gemma-3-27b-it", "gemma 3 27b-it")]
    [InlineData("Mistral Small 3.2", "Mistral Small 3.2")]
    [InlineData("Qwen3.6-35B-A3B-UD-Q4_K_XL", "Qwen 3.6 35B-A3B-UD-Q4_K_XL")]
    [InlineData("phi4", "phi 4")]
    public void A_models_name_is_spaced_as_a_person_reads_it(string name, string readable) =>
        Assert.Equal(readable, ModelNames.Readable(name));

    private static Task<HostStatusBody> SetupAsync(TestClient client) =>
        client.CallAsync<HostStatusRequestBody, HostStatusBody>(UiMethods.HostStatus, new HostStatusRequestBody(Setup: true));

    /// <summary>The owner's data folder as he left it: his tuned build, his Qwen file, and his <c>local-server.txt</c> naming both.</summary>
    private string OwnersFolder(bool withServer, bool withProjector = false)
    {
        string runtime = Directory.CreateDirectory(Path.Combine(_root, "AG1W", "runtime")).FullName;
        if (withServer)
        {
            File.WriteAllText(Path.Combine(runtime, "llama-server.exe"), "x");
        }

        string model = GgufBuilder.Model("qwen35moe", "Qwen3.6-35B-A3B", layers: 2, context: 262_144)
            .U32("qwen35moe.expert_count", 256)
            .U32("qwen35moe.expert_used_count", 8)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64, experts: 128)
            .Write(Path.Combine(_root, "models", "Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf"));
        if (withProjector)
        {
            new GgufBuilder().Text("general.architecture", "clip").Text("general.type", "mmproj").Tensor("v.patch_embd.weight", [16, 16], 64)
                .Write(Path.Combine(_root, "models", "mmproj-BF16.gguf"));
        }

        string file = Path.Combine(_root, "desktop", "local-server.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file,
        [
            "# The local model AG1 Sharp starts when it is in use and not running. Edit freely; the port must stay 8080.",
            "executable=" + Path.Combine(runtime, "llama-server.exe"),
            $"arguments=--model \"{model}\" --alias Qwen3.6-35B-A3B-UD-Q4_K_XL --host 127.0.0.1 --port 8080 --flash-attn on --ctx-size 90000 --cache-type-k q8_0 --cache-type-v q8_0 --no-webui --jinja --parallel 1 --batch-size 256 --ubatch-size 128 --threads 12 --threads-batch 12 --n-gpu-layers 99 --n-cpu-moe 20 --kv-unified --fit off --prio 2 --reasoning-preserve",
        ]);
        return file;
    }
}
