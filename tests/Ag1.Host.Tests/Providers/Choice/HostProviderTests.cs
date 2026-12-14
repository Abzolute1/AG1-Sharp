using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;

namespace Ag1.Host.Tests.Providers.Choice;

/// <summary>
/// A Host with a provider (plan revision 68, design notes C1, C2 and C4), against a loopback
/// fixture server: a Host told a profile it does not have does not start; a local session reaches its registered fixture
/// offline, asks the server's tokenizer first and sends no key; a remote session's key comes from the vault, and a Host
/// with none sends nothing; a recorded session holds no key, nor does anything the Host wrote.
/// </summary>
public sealed class HostProviderTests : IAsyncDisposable
{
    private const string Canary = "canary-key-11a-0123456789abcdef";
    private readonly FixtureServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task A_Host_told_a_profile_it_does_not_have_does_not_start_and_creates_nothing()
    {
        string container = Ag1.Testing.Manifest.TestManifest.CreateFolder("ag1s-provider-");
        try
        {
            var options = new HostOptions(Path.Combine(container, "data"), "ag1s-test-unused", AppContext.BaseDirectory, ProbeToolchain.Directory, Offline: true, "test-host", Path.Combine(container, "records"), Provider: "openai") { Containers = Ag1.Testing.Containment.NoContainers.Instance };

            Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => HostRuntime.StartAsync(options, new FixedVerifier(), TimeProvider.System, Ct));

            Assert.Equal(ErrorCodes.ProviderProfileInvalid, refused.Code);
            Assert.False(Directory.Exists(options.DataDirectory));
            Assert.False(Directory.Exists(options.RecordDirectory));
        }
        finally
        {
            Ag1.Testing.Manifest.TestManifest.DeleteFolder(container);
        }
    }

    [Fact]
    public async Task A_local_session_asks_the_tokenizer_then_reaches_its_registered_fixture_offline_with_no_key()
    {
        _server.Answer(FixtureAnswer.Text(404, "not found"));
        _server.Answer(FixtureAnswer.Text(404, "not found"));
        _server.Answer(FixtureAnswer.EventStream(Fixture("openai", "text-simple")));
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(_server.Origin) };
        await using HostBench bench = await HostBench.StartAsync(providers: new ProviderComposition(local, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin]));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Say hello.");

        Assert.Equal((TurnOutcome.EndTurn, "Hello.", null), (result.Outcome, result.FinalText, result.ErrorCode));
        // The window first (plan revision 121, C20): the server answers 404 here, so the profile's stands.
        Assert.Equal([("GET", "/props"), ("POST", "/tokenize"), ("POST", "/v1/chat/completions")], _server.Requests.Select(static seen => (seen.Method, seen.Target)));
        FixtureRequest sent = _server.Requests[2];
        Assert.Null(sent.Header("Authorization"));
        using JsonDocument body = JsonDocument.Parse(sent.Body);
        Assert.Equal("local", body.RootElement.GetProperty("model").GetString());
        Assert.True(body.RootElement.GetProperty("cache_prompt").GetBoolean());
    }

    [Fact]
    public async Task A_remote_session_in_a_Host_with_no_key_fails_its_request_and_connects_nowhere()
    {
        var resolver = new ScriptedResolver().Answer("api.anthropic.com", "93.184.215.14");
        var connector = new FixtureConnector(_server);
        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, connector, new EmptyVault(), []));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Say hello.");

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.SecretUnavailable.Value), (result.Outcome, result.ErrorCode));
        Assert.Equal(0, connector.Connections);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_remote_session_in_an_offline_Host_fails_its_request_before_anything_is_resolved_or_opened()
    {
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", Canary);
        var resolver = new ScriptedResolver().Answer("api.anthropic.com", "93.184.215.14");
        var connector = new FixtureConnector(_server);
        await using HostBench bench = await HostBench.StartAsync(offline: true, providers: new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, connector, vault, []));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Say hello.");

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.OfflineViolation.Value), (result.Outcome, result.ErrorCode));
        Assert.Empty(resolver.Asked);
        Assert.Equal(0, connector.Connections);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_recorded_remote_session_sends_its_key_from_the_vault_and_no_file_the_Host_wrote_holds_it()
    {
        _server.Answer(FixtureAnswer.EventStream(Fixture("anthropic", "text-simple")));
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("anthropic", Canary);
        var resolver = new ScriptedResolver().Answer("api.anthropic.com", "93.184.215.14");
        await using HostBench bench = await HostBench.StartAsync(offline: false, record: true, providers: new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, new FixtureConnector(_server), vault, []));
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Say hello.");

        Assert.Equal((TurnOutcome.EndTurn, "Hello."), (result.Outcome, result.FinalText));
        FixtureRequest sent = Assert.Single(_server.Requests);
        Assert.Equal(("POST", "/v1/messages", Canary, "2026-10-21"), (sent.Method, sent.Target, sent.Header("x-api-key"), sent.Header("anthropic-version")));
        TranscriptEntry recorded = Assert.Single(Transcript.Parse(await File.ReadAllTextAsync(Path.Combine(bench.Options.RecordDirectory!, $"{session.SessionId}-1.jsonl"), Ct)).Entries);
        Assert.Contains(recorded.Respond, static one => one is TextDelta { Text: "Hello." });

        // Every file the Host wrote, the journal, its blobs and the recording among them, once the Host has stopped.
        await bench.StopAsync();
        byte[] key = Encoding.UTF8.GetBytes(Canary);
        string[] written = Directory.GetFiles(Path.GetDirectoryName(bench.Options.DataDirectory)!, "*", SearchOption.AllDirectories);
        Assert.Contains(written, static file => file.EndsWith(".jsonl", StringComparison.Ordinal));
        Assert.All(written, file => Assert.True(File.ReadAllBytes(file).AsSpan().IndexOf(key) < 0, file));
    }

    private static string Fixture(string protocol, string name) => File.ReadAllText(RepositoryPaths.Fixture("providers", protocol, name + ".sse"));
}
