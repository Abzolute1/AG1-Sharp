using Ag1.Contracts.Ipc;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// The first screen in one call (first-run data of 2026-12-03): <c>host.status</c> with <c>setup: true</c> tells an owner whether a
/// model can be used, which keys are stored, which servers answer on this PC and whether a folder is granted; an automation client and
/// a plain status are told none of it.
/// </summary>
public sealed class FirstRunStatusTests : IAsyncDisposable
{
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task With_nothing_set_up_the_status_says_so_and_a_granted_folder_is_seen()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);

        HostStatusBody plain = await owner.StatusAsync();
        HostSetupBody before = (await SetupAsync(owner)).Setup!;
        await owner.GrantAsync(bench.NewDirectory());
        HostSetupBody after = (await SetupAsync(owner)).Setup!;
        HostStatusBody automation = await SetupAsync(script);

        Assert.Null(plain.Setup);
        Assert.Equal((false, null, 0, false), (before.ModelReady, before.DefaultModel, before.ModelsAvailable, before.FolderGranted));
        Assert.Empty(before.Keys);
        Assert.Empty(before.LocalServers);
        Assert.True(after.FolderGranted);
        Assert.Null(automation.Setup);
    }

    [Fact]
    public async Task A_server_found_on_this_PC_makes_a_model_ready_in_the_one_call()
    {
        _server.Respond(static seen => seen.Target switch
        {
            "/v1/models" => FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"C:\\models\\Qwen 3.6 35B.gguf","object":"model"}]}"""),
            "/props" => FixtureAnswer.Text(200, """{"default_generation_settings":{"n_ctx":65536}}"""),
            _ => FixtureAnswer.Text(404, "not found"),
        });
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin], Detect: [new("llamacpp", _server.Origin)]));
        TestClient owner = await bench.ConnectAsync();
        string id = "local-llamacpp-" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        HostSetupBody setup = (await SetupAsync(owner)).Setup!;

        Assert.Equal((true, id, false), (setup.ModelReady, setup.DefaultModel, setup.FolderGranted));
        Assert.True(setup.ModelsAvailable >= 1);
        Assert.Equal([id], setup.LocalServers);
        Assert.Empty(setup.Keys);
    }

    private static Task<HostStatusBody> SetupAsync(TestClient client) =>
        client.CallAsync<HostStatusRequestBody, HostStatusBody>(UiMethods.HostStatus, new HostStatusRequestBody(Setup: true));
}
