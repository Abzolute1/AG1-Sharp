using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Secrets;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Web;

/// <summary>
/// Tavily as the second keyed search (2026-12-13), at the Host: its key is kept in the vault under its own name and added by the Host as
/// <c>Authorization: Bearer</c> to a request for Tavily's API alone, never to another origin and never for Brave; the choice and
/// whether a key is kept go round the settings; and a search with Tavily chosen goes to Tavily with the key while the page read after
/// it, the tool host and the journal never see the key.
/// </summary>
public sealed class TavilySearchTests
{
    private const string Key = "tvly-test-key-0123456789";
    private const string BraveKey = "brave-test-key-0123456789";

    private const string TavilyJson = """
        {"query":"qwen 4","results":[{"title":"Qwen 4 released","url":"https://news.example.org/qwen-4","content":"The Qwen team released Qwen 4.","score":0.81,"raw_content":null}],"response_time":1.2,"request_id":"r-1"}
        """;

    private const string Page = "<html><head><title>Qwen 4 released</title></head><body><article><h1>Qwen 4</h1><p>Released today.</p></article></body></html>";

    private static readonly KeyValuePair<string, string>[] Accept = [new("Accept", "application/json")];

    [Theory]
    [InlineData("https://api.tavily.com", "Authorization", "Bearer " + Key)]
    [InlineData("https://api.search.brave.com", "X-Subscription-Token", BraveKey)]
    public async Task Each_key_goes_to_its_own_search_s_origin_alone(string origin, string header, string value)
    {
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("tavily-search", Key);
        vault.Set("brave-search", BraveKey);

        KeyValuePair<string, string>[] sent = await SearchKeys.WithKeyAsync(vault, origin, Accept, CancellationToken.None);

        Assert.Equal([.. Accept, new(header, value)], sent);
    }

    [Theory]
    [InlineData("https://www.bing.com")]
    [InlineData("https://html.duckduckgo.com")]
    [InlineData("http://api.tavily.com")]
    [InlineData("https://api.tavily.com:8443")]
    [InlineData("https://tavily.com")]
    [InlineData("https://news.example.org")]
    public async Task No_key_goes_to_any_other_origin(string origin)
    {
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("tavily-search", Key);
        vault.Set("brave-search", BraveKey);

        KeyValuePair<string, string>[] sent = await SearchKeys.WithKeyAsync(vault, origin, Accept, CancellationToken.None);

        Assert.Equal(Accept, sent);
        Assert.Equal(0, vault.Asked);
    }

    [Fact]
    public async Task Without_a_Tavily_key_nothing_is_added_and_the_Brave_key_is_not_sent_in_its_place()
    {
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("brave-search", BraveKey);

        KeyValuePair<string, string>[] sent = await SearchKeys.WithKeyAsync(vault, "https://api.tavily.com", Accept, CancellationToken.None);

        Assert.Equal(Accept, sent);
    }

    [Fact]
    public async Task Tavily_and_its_key_go_round_the_settings_beside_Brave_s()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        WebSettingsBody first = await owner.CallAsync<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, new EmptyBody());
        _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "tavily-search", Encoding.UTF8.GetBytes(Key)));
        WebSettingsBody chosen = await owner.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, new WebSettingsSetBody("tavily"));
        _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "brave-search", Encoding.UTF8.GetBytes(BraveKey)));
        WebSettingsBody both = await owner.CallAsync<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, new EmptyBody());

        Assert.Equal(("auto", false, false), (first.Provider, first.BraveKey, first.TavilyKey));
        Assert.Equal(["auto", "duckduckgo", "bing", "brave", "tavily"], first.Providers, StringComparer.Ordinal);
        Assert.Equal(("tavily", false, true), (chosen.Provider, chosen.BraveKey, chosen.TavilyKey));
        Assert.Equal(("tavily", true, true), (both.Provider, both.BraveKey, both.TavilyKey));
    }

    [Fact]
    public async Task A_search_with_Tavily_carries_its_key_to_Tavily_alone_in_a_header_and_never_to_the_journal()
    {
        await using var server = new LoopbackHttpServer
        {
            Respond = static request => request.StartsWith("POST /search ", StringComparison.Ordinal)
                ? LoopbackHttpServer.Ok(TavilyJson, "Content-Type: application/json")
                : LoopbackHttpServer.Ok(Page, "Content-Type: text/html; charset=utf-8"),
        };
        var resolver = new ScriptedResolver();
        for (int index = 0; index < 4; index++)
        {
            resolver.Answer("api.tavily.com", EgressBench.Public).Answer("news.example.org", EgressBench.Public);
        }

        var composition = new HostComposition(ToolCatalog.CreateDefault(), Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe"), resolver, new LoopbackConnector(server));
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        TestClient owner = await bench.ConnectAsync();
        _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "tavily-search", Encoding.UTF8.GetBytes(Key)));
        _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "brave-search", Encoding.UTF8.GetBytes(BraveKey)));
        _ = await owner.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, new WebSettingsSetBody("tavily"));
        string script = HostBench.Script(
            ModelScript.Call(("c1", "web_search", """{"query": "qwen 4"}""")),
            ModelScript.Call(("c2", "web_fetch", """{"url": "https://news.example.org/qwen-4"}""")),
            ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(Transcript: script, Mode: "full-access"));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "What is new with Qwen 4?");

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        string search = Assert.Single(server.Requests, static request => request.StartsWith("POST /search ", StringComparison.Ordinal));
        Assert.Contains("Authorization: Bearer " + Key + "\r\n", search, StringComparison.Ordinal);
        Assert.DoesNotContain(BraveKey, search, StringComparison.Ordinal);
        Assert.Contains("\"query\":\"qwen 4\"", search, StringComparison.Ordinal);
        Assert.Equal(1, search.Split(Key).Length - 1);
        string fetch = Assert.Single(server.Requests, static request => request.StartsWith("GET /qwen-4 ", StringComparison.Ordinal));
        Assert.DoesNotContain(Key, fetch, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.DoesNotContain(events, static payload => payload.ToString().Contains(Key, StringComparison.Ordinal));
        Assert.DoesNotContain(events, static payload => payload.ToString().Contains(BraveKey, StringComparison.Ordinal));
    }
}
