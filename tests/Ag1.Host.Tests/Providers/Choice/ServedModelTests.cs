using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Choice;

/// <summary>
/// The served model's name on <c>model.list</c> (plan revision 89, design notes C34): what a local server
/// reports at <c>/v1/models</c>, asked through the Host's loopback egress, at most once a minute; nothing when it does not
/// answer plainly.
/// </summary>
public sealed class ServedModelTests : IAsyncDisposable
{
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task The_local_profile_in_use_carries_the_model_its_server_reports_asked_once_a_minute()
    {
        _server.Respond(static request => request.Target.EndsWith("/v1/models", StringComparison.Ordinal)
            ? FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"qwen3.6-35b-a3b-q4_k_m.gguf","object":"model"}]}""")
            : request.Target.EndsWith("/props", StringComparison.Ordinal)
                ? FixtureAnswer.Text(200, """{"default_generation_settings":{"n_ctx":131072}}""")
                : FixtureAnswer.Text(404, "not found"));
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(local, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin]));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        ModelListBody first = await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody());
        ModelListBody second = await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody());

        Assert.Equal("qwen3.6-35b-a3b-q4_k_m.gguf", first.Profiles[0].Served);
        Assert.Equal("qwen3.6-35b-a3b-q4_k_m.gguf", second.Profiles[0].Served);
        Assert.Equal(131_072, first.Profiles[0].ContextWindow);
        Assert.Equal(131_072, second.Models!.Single(info => string.Equals(info.Id, first.Profiles[0].Id, StringComparison.Ordinal)).ContextWindow);
        Assert.Single(_server.Requests, static request => request.Target.EndsWith("/props", StringComparison.Ordinal));
        Assert.All(first.Profiles.Skip(1), static profile => Assert.Null(profile.Served));
        Assert.Single(_server.Requests, static request => request.Target.EndsWith("/v1/models", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_server_that_does_not_answer_plainly_leaves_the_name_unsaid()
    {
        _server.Respond(static _ => FixtureAnswer.Text(500, "no"));
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(local, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin]));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        ModelListBody listed = await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody());

        Assert.Null(listed.Profiles[0].Served);
    }

    [Fact]
    public void Only_a_printable_first_id_of_a_plain_list_is_taken()
    {
        Assert.Equal("m-1", ServedModel.IdOf(Encoding.UTF8.GetBytes("""{"data":[{"id":"m-1"},{"id":"m-2"}]}""")));
        Assert.Null(ServedModel.IdOf(Encoding.UTF8.GetBytes("""{"data":[]}""")));
        Assert.Null(ServedModel.IdOf(Encoding.UTF8.GetBytes("""{"data":[{"name":"m-1"}]}""")));
        Assert.Null(ServedModel.IdOf(Encoding.UTF8.GetBytes("""{"data":[{"id":"bad\u0007id"}]}""")));
        Assert.Null(ServedModel.IdOf(Encoding.UTF8.GetBytes("[1]")));
        Assert.Null(ServedModel.IdOf(Encoding.UTF8.GetBytes("not json")));
        Assert.Null(ServedModel.IdOf(Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"" + new string('a', ServedModel.MaxId + 1) + "\"}]}")));
    }
}
