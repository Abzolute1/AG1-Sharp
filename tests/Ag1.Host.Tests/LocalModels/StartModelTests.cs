using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// The model the local server starts with (D-P8-97, 2026-12-04): with two models in the library, library order used to decide, so the
/// older one always won. The owner now chooses one (<c>localmodel.start.set</c>, owner only); the Host honours it wherever it names the
/// local model (the list and the sessions' model), falls back to the first that can run with the reason when the chosen one cannot, and
/// forgets the choice with the model.
/// </summary>
public sealed class StartModelTests
{
    [Fact]
    public async Task The_owner_chooses_the_model_the_server_starts_with_and_sessions_are_told_of_that_model()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        _ = await AddBackendAsync(bench, owner, "main");
        (LocalModelBody older, LocalModelBody newer) = await TwoModelsAsync(bench, owner);

        LocalModelListBody before = await owner.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody());
        Assert.Equal(new LocalStartBody(null, older.Id, null), before.Start);
        Assert.Equal("Older Model", await LocalNameAsync(owner));

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody(newer.Id)));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody("0000000000000000")));
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Equal(ErrorCodes.LocalModelUnknown.Value, unknown.Code);
        Assert.Equal(new LocalStartBody(null, older.Id, null), (await automation.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody())).Start);

        LocalModelListBody chosen = await owner.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody(newer.Id));
        Assert.Equal(new LocalStartBody(newer.Id, newer.Id, null), chosen.Start);
        Assert.Equal(new LocalStartBody(newer.Id, newer.Id, null), (await automation.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody())).Start);
        Assert.Equal("Newer Model", await LocalNameAsync(owner));

        LocalModelListBody cleared = await owner.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody());
        Assert.Equal(new LocalStartBody(null, older.Id, null), cleared.Start);
        Assert.Equal("Older Model", await LocalNameAsync(owner));
    }

    [Fact]
    public async Task A_chosen_model_that_cannot_run_gives_way_to_the_first_that_can_with_the_reason_and_is_forgotten_with_the_model()
    {
        await using HostBench bench = await LocalBench.StartAsync(new LocalComposition(Machine: static () => LocalBench.OwnersPc));
        TestClient owner = await bench.ConnectAsync();
        _ = await AddBackendAsync(bench, owner, "main");
        (LocalModelBody older, LocalModelBody newer) = await TwoModelsAsync(bench, owner);
        BackendBody spare = await AddBackendAsync(bench, owner, "spare");
        _ = await owner.CallAsync<LocalSettingsWriteBody, LocalSettingsBody>(LocalMethods.SettingsWrite, new LocalSettingsWriteBody(newer.Id, new Dictionary<string, string>(StringComparer.Ordinal), PinBackend: true, BackendId: spare.Id));
        _ = await owner.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody(newer.Id));
        Assert.Equal("Newer Model", await LocalNameAsync(owner));

        // The backend it is pinned to loses its server program: the choice stands, the first model that can run starts, and the list says why.
        File.Delete(Path.Combine(spare.Folder, "llama-server.exe"));
        LocalModelListBody listed = await owner.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody());
        Assert.Equal(new LocalStartBody(newer.Id, older.Id, "its backend spare has no llama-server.exe any more"), listed.Start);
        LocalModelListBody again = await owner.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody(newer.Id));
        Assert.Equal(listed.Start, again.Start);
        Assert.Equal("Older Model", await LocalNameAsync(owner));

        // Forgetting the chosen model forgets the choice; adding it again does not bring the choice back.
        LocalModelListBody removed = await owner.CallAsync<LocalModelRefBody, LocalModelListBody>(LocalMethods.ModelRemove, new LocalModelRefBody(newer.Id));
        Assert.Equal(new LocalStartBody(null, older.Id, null), removed.Start);
        Assert.Equal("Older Model", await LocalNameAsync(owner));
        _ = await owner.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody(newer.Path));
        Assert.Equal(new LocalStartBody(null, older.Id, null), (await owner.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody())).Start);
    }

    /// <summary>The name the Host gives the local model sessions use: the model the server starts with (<c>LocalModelService.Startable</c>).</summary>
    private static async Task<string?> LocalNameAsync(TestClient client)
    {
        ModelListBody listed = await client.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        return listed.Models!.Single(static model => string.Equals(model.Id, "local", StringComparison.Ordinal)).DisplayName;
    }

    /// <summary>Two small models, the older first in the library's order.</summary>
    private static async Task<(LocalModelBody Older, LocalModelBody Newer)> TwoModelsAsync(HostBench bench, TestClient owner)
    {
        string folder = bench.NewDirectory("models");
        string older = Tiny("Older Model").Write(Path.Combine(folder, "Older-Model-Q4_K_M.gguf"));
        string newer = Tiny("Newer Model").Write(Path.Combine(folder, "Newer-Model-Q4_K_M.gguf"));
        return (
            await owner.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody(older)),
            await owner.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody(newer)));
    }

    /// <summary>A backend named <paramref name="name"/> whose folder holds a server program.</summary>
    private static async Task<BackendBody> AddBackendAsync(HostBench bench, TestClient owner, string name)
    {
        string folder = bench.NewDirectory("llama-" + name);
        await File.WriteAllTextAsync(Path.Combine(folder, "llama-server.exe"), "x", TestContext.Current.CancellationToken);
        BackendListBody listed = await owner.CallAsync<BackendAddBody, BackendListBody>(LocalMethods.BackendAdd, new BackendAddBody(folder, name));
        return listed.Backends.Single(backend => string.Equals(backend.Name, name, StringComparison.Ordinal));
    }

    private static GgufBuilder Tiny(string name) =>
        GgufBuilder.Model("llama", name, layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64);
}
