using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The web tools through a real Host (plan revision 76, design notes C21): <c>web_search</c> runs in the
/// shipped tool host in the network tier, every request goes through the Host's egress to a loopback server that stands in
/// for the web, the result taints the session, and the pages it drew on reach a subscriber live and come back on
/// <c>conversation.read</c>. The page served is test data written in the shape of DuckDuckGo's.
/// </summary>
public sealed class WebCallTests
{
    private const string Results = """
        <html><body>
        <div class="result"><a class="result__a" href="https://docs.example.org/guide">The guide</a><a class="result__snippet">How it works.</a></div>
        <div class="result"><a class="result__a" href="https://blog.example.net/post">A post</a></div>
        </body></html>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_web_search_goes_through_the_host_taints_the_session_and_reads_back_with_its_sources()
    {
        await using var server = new LoopbackHttpServer { Response = LoopbackHttpServer.Ok(Results, "Content-Type: text/html; charset=utf-8") };
        var resolver = new ScriptedResolver();
        for (int index = 0; index < 4; index++)
        {
            resolver.Answer("html.duckduckgo.com", EgressBench.Public).Answer("icons.duckduckgo.com", EgressBench.Public);
        }

        var composition = new HostComposition(ToolCatalog.CreateDefault(), Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe"), resolver, new LoopbackConnector(server));
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "web_search", """{"maxResults": 2, "query": "how it works"}""")),
            ModelScript.Say("Found it.")));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();

        // In Standard, the default since the access levels of 2026-12-03, the search is not asked about: the level itself opens
        // its origins to the Host's egress.
        await owner.PromptAsync(session.SessionId, "Search for it.");

        TurnToolBody done = watcher.EventsOf<TurnToolBody>(UiMethods.TurnTool).Single(static tool => string.Equals(tool.State, "done", StringComparison.Ordinal));
        Assert.Equal(["docs.example.org", "blog.example.net"], done.Sources!.Select(static source => source.Host), StringComparer.Ordinal);
        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        ConversationCallBody call = Assert.Single(read.Turns[0].Answers[0].Calls!);
        Assert.Equal((CallOutcomes.Done, "how it works"), (call.Outcome, call.Summary));
        Assert.Equal(
            [("https://docs.example.org/guide", "The guide", "docs.example.org"), ("https://blog.example.net/post", "A post", "blog.example.net")],
            call.Sources!.Select(static source => (source.Address, source.Title, source.Host)));
        Assert.All(call.Sources!, static source => Assert.Null(source.Icon));
        Assert.Contains((await bench.EventsAsync()).OfType<SessionTainted>(), static taint => string.Equals(taint.Source, "web:https://html.duckduckgo.com", StringComparison.Ordinal));
        Assert.StartsWith("POST /html/ ", server.Requests[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_whose_arguments_are_not_canonical_is_linked_to_its_operation()
    {
        // The model's text has spaces and another order; the Kernel keys the call by the canonical form (C21's fix).
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "read", """{ "limit": 2,  "path": "notes.txt" }"""), ("c2", "ls", """{"path": "ws:/"}""")),
            ModelScript.Say("Read.")));

        await owner.PromptAsync(session.SessionId, "Read it.");

        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        Assert.Equal([CallOutcomes.Done, CallOutcomes.Done], read.Turns[0].Answers[0].Calls!.Select(static call => call.Outcome), StringComparer.Ordinal);
    }
}
