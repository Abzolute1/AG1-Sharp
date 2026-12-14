using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Web;

/// <summary>
/// The user's web search choices and the live sites at the Host (2026-12-03), with a stand-in server for the web: the choices are read
/// and set by the owner alone and go with each search; the user's Brave key goes from the vault to Brave's API alone, at the send,
/// never to the tool host or the journal; and every site a web tool contacts is told to subscribers as it is contacted and as it ends.
/// </summary>
public sealed class WebSiteEventsTests
{
    private const string Key = "brave-test-key-0123456789";

    private const string BraveJson = """
        {"type":"search","web":{"results":[{"title":"Qwen 4 released","url":"https://news.example.org/qwen-4","description":"The Qwen team released Qwen 4."}]}}
        """;

    private const string Page = "<html><head><title>Qwen 4 released</title></head><body><article><h1>Qwen 4</h1><p>Released today.</p></article></body></html>";

    [Fact]
    public async Task The_choices_are_the_owner_s_to_set_and_a_bad_one_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        WebSettingsBody first = await owner.CallAsync<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, new EmptyBody());
        WebSettingsBody set = await owner.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, new WebSettingsSetBody("bing", "uk-en", WebIconSources.Service));
        WebSettingsBody read = await automation.CallAsync<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, new EmptyBody());
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, new WebSettingsSetBody("brave")));
        HostCallException bad = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, new WebSettingsSetBody(Region: "mars")));

        Assert.Equal(("auto", string.Empty, "site", false), (first.Provider, first.Region, first.Icons, first.BraveKey));
        Assert.Equal(["auto", "duckduckgo", "bing", "brave", "tavily"], first.Providers, StringComparer.Ordinal);
        Assert.Contains(first.Regions, static region => region is { Value: "us-en", Name: "United States (English)" });
        Assert.Equal(("bing", "uk-en", "service"), (set.Provider, set.Region, set.Icons));
        Assert.Equal(set.Provider, read.Provider);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Equal(ErrorCodes.TextMalformed.Value, bad.Code);
    }

    [Fact]
    public async Task A_search_with_Brave_carries_the_key_to_Brave_alone_and_each_site_is_told_as_it_is_contacted()
    {
        await using var server = new LoopbackHttpServer
        {
            Respond = static request => request.StartsWith("GET /res/v1/web/search?", StringComparison.Ordinal)
                ? LoopbackHttpServer.Ok(BraveJson, "Content-Type: application/json")
                : LoopbackHttpServer.Ok(Page, "Content-Type: text/html; charset=utf-8"),
        };
        var resolver = new ScriptedResolver();
        for (int index = 0; index < 4; index++)
        {
            resolver.Answer("api.search.brave.com", EgressBench.Public).Answer("news.example.org", EgressBench.Public);
        }

        var composition = new HostComposition(ToolCatalog.CreateDefault(), Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe"), resolver, new LoopbackConnector(server));
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        TestClient owner = await bench.ConnectAsync();
        _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "brave-search", Encoding.UTF8.GetBytes(Key)));
        WebSettingsBody chosen = await owner.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, new WebSettingsSetBody("brave", "us-en"));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();
        string script = HostBench.Script(
            ModelScript.Call(("c1", "web_search", """{"query": "qwen 4"}""")),
            ModelScript.Call(("c2", "web_fetch", """{"url": "https://news.example.org/qwen-4"}""")),
            ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(Transcript: script, Mode: "full-access"));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "What is new with Qwen 4?");

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        Assert.True(chosen.BraveKey);
        string search = Assert.Single(server.Requests, static request => request.StartsWith("GET /res/v1/web/search?", StringComparison.Ordinal));
        Assert.Contains("&country=us&search_lang=en", search, StringComparison.Ordinal);
        Assert.Contains("X-Subscription-Token: " + Key + "\r\n", search, StringComparison.Ordinal);
        string fetch = Assert.Single(server.Requests, static request => request.StartsWith("GET /qwen-4 ", StringComparison.Ordinal));
        Assert.DoesNotContain(Key, fetch, StringComparison.Ordinal);
        Assert.Equal(
            [("api.search.brave.com", WebSiteStates.Searching), ("api.search.brave.com", WebSiteStates.Read), ("news.example.org", WebSiteStates.Reading), ("news.example.org", WebSiteStates.Read)],
            watcher.EventsOf<WebSiteBody>(WebMethods.Site).Where(site => site.SessionId == session.SessionId).Select(static site => (site.Host, site.State)));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.DoesNotContain(events, static payload => payload.ToString().Contains(Key, StringComparison.Ordinal));
    }
}
