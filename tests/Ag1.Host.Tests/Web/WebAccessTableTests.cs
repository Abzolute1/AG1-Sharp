using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Web;

/// <summary>
/// The web tools at every access level, through a real Host and the shipped tool host, to a stand-in server (the owner's failed search
/// of 2026-12-03): a search and a page of each of two sites, in a chat with no folder and in a session with one. Standard and Full
/// access ask nothing (the owner: models must not be hindered on the web); Locked down asks each time. Every call reaches the server.
/// Before the fix the level allowed the call and the Host's egress then refused it for want of an allow-list entry, which the model
/// was told as <c>AG1-EGR-006: EgressNotAllowed</c>.
/// </summary>
public sealed class WebAccessTableTests
{
    private const string Article = "https://news.example.org/qwen-4";
    private const string Second = "https://blog.example.net/qwen-4-benchmarks";

    private const string Results = """
        <html><body>
        <div class="result"><a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fnews.example.org%2Fqwen-4">Qwen 4 released</a><a class="result__snippet">The new models.</a></div>
        </body></html>
        """;

    private const string Page = """
        <html><head><title>Qwen 4 released</title></head><body><nav>Home | News</nav>
        <article><h1>Qwen 4 released</h1><p>The team released the Qwen 4 family today.</p></article></body></html>
        """;

    [Fact]
    public async Task The_owner_s_case_full_access_in_a_chat_with_no_folder_searches_and_reads_without_a_question()
    {
        Row row = await RunAsync("full-access", folder: false);

        Assert.Empty(row.Asked);
        Assert.Equal(3, row.Succeeded);
        Assert.Contains(row.Requests, static request => request.StartsWith("GET /news/search?format=rss&q=latest%20Qwen%204%20news", StringComparison.Ordinal));
        Assert.Contains(row.Requests, static request => request.StartsWith("POST /html/ ", StringComparison.Ordinal));
        Assert.Contains(row.Requests, static request => request.StartsWith("GET /qwen-4 ", StringComparison.Ordinal));
        Assert.Contains(row.Requests, static request => request.StartsWith("GET /qwen-4-benchmarks ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("standard", false, new string[0])]
    [InlineData("standard", true, new string[0])]
    [InlineData("full-access", true, new string[0])]
    [InlineData("locked-down", false, new[] { "web_search", "web_fetch", "web_fetch" })]
    [InlineData("locked-down", true, new[] { "web_search", "web_fetch", "web_fetch" })]
    public async Task Each_level_asks_what_its_table_says_and_every_call_reaches_the_site(string level, bool folder, string[] asked)
    {
        Row row = await RunAsync(level, folder);

        Assert.Equal(asked, row.Asked, StringComparer.Ordinal);
        Assert.Equal(3, row.Succeeded);
        Assert.Equal(4, row.Requests.Count);
    }

    private static async Task<Row> RunAsync(string level, bool folder)
    {
        await using var server = new LoopbackHttpServer
        {
            Respond = static request => LoopbackHttpServer.Ok(request.StartsWith("POST /html/ ", StringComparison.Ordinal) ? Results : Page, "Content-Type: text/html; charset=utf-8"),
        };
        var resolver = new ScriptedResolver();
        for (int index = 0; index < 4; index++)
        {
            resolver.Answer("html.duckduckgo.com", EgressBench.Public).Answer("www.bing.com", EgressBench.Public).Answer("news.example.org", EgressBench.Public).Answer("blog.example.net", EgressBench.Public);
        }

        var composition = new HostComposition(ToolCatalog.CreateDefault(), Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe"), resolver, new LoopbackConnector(server));
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static shown => new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests(), ForSession: true);
        WorkspaceId? workspace = folder ? (await owner.GrantAsync(bench.NewDirectory())).WorkspaceId : null;
        string script = HostBench.Script(
            ModelScript.Call(("c1", "web_search", """{"query": "latest Qwen 4 news"}""")),
            ModelScript.Call(("c2", "web_fetch", "{\"url\": \"" + Article + "\"}")),
            ModelScript.Call(("c3", "web_fetch", "{\"url\": \"" + Second + "\"}")),
            ModelScript.Say("Here is the news."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace, script, level));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Can you search the web for me about the latest Qwen 4 news and summarize it for me?");

        Assert.Equal((TurnOutcome.EndTurn, "Here is the news."), (turn.Outcome, turn.FinalText));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        HashSet<OperationId> web = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "web_search" or "web_fetch").Select(static proposed => proposed.OperationId)];
        string[] asked = [.. owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Where(static question => string.Equals(question.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal)).Select(static question => question.Tool)];
        Assert.DoesNotContain(events.OfType<EgressDenied>(), denied => web.Contains(denied.OperationId));
        return new Row(asked, events.OfType<OpSucceeded>().Count(succeeded => web.Contains(succeeded.OperationId)), server.Requests);
    }

    private sealed record Row(string[] Asked, int Succeeded, IReadOnlyList<string> Requests);
}
