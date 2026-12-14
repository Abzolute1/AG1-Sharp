using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Web;

/// <summary>P6's loopback stand-in for the web behind a Host's egress, and one session whose model fetches a URL once.</summary>
internal static class WebBench
{
    /// <summary>A composition whose resolver answers the lookups with <paramref name="answers"/>, in order, then the icons' host.</summary>
    public static (HostComposition Composition, ScriptedResolver Resolver, LoopbackConnector Connector) Compose(LoopbackHttpServer server, IReadOnlyList<(string Host, string[] Addresses)> answers)
    {
        var resolver = new ScriptedResolver();
        foreach ((string host, string[] addresses) in answers)
        {
            _ = resolver.Answer(host, addresses);
        }

        for (int index = 0; index < 2; index++)
        {
            _ = resolver.Answer("icons.duckduckgo.com", EgressBench.Public);
        }

        var connector = new LoopbackConnector(server);
        return (new HostComposition(ToolCatalog.CreateDefault(), Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe"), resolver, connector), resolver, connector);
    }

    /// <summary>Has a session's model fetch <paramref name="url"/> once, every question approved, and answers the journal.</summary>
    public static async Task<IReadOnlyList<EventPayload>> FetchAsync(HostBench bench, string url)
    {
        ArgumentNullException.ThrowIfNull(bench);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string arguments = "{\"url\":\"" + System.Text.Json.JsonEncodedText.Encode(url) + "\"}";
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "web_fetch", arguments)), ModelScript.Say("Done.")));
        _ = await owner.PromptAsync(session.SessionId, "Read that page.");
        return await bench.EventsAsync();
    }

    /// <summary>The operations of <c>web_fetch</c> in <paramref name="events"/>.</summary>
    public static IReadOnlyList<OperationId> FetchOperations(IReadOnlyList<EventPayload> events) =>
        [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "web_fetch").Select(static proposed => proposed.OperationId)];
}
