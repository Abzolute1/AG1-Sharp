using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// A stdio server kept live for a session, through the whole composed path (audit 2026-12-02 T3, T10): the Host's own Kernel, its
/// sessions, its launcher and a real contained start. A stateful server keeps its state across two calls of one session and not
/// across sessions; it ends when its session closes; a JSON-RPC error and every kind of content reach the model as the server's
/// words, inside its envelope.
/// </summary>
public sealed class McpLiveSessionTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(90);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_stateful_server_keeps_its_state_across_two_calls_of_one_session_and_not_across_sessions_and_ends_with_its_session()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--stateful");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "count", "allow", "read");
        int launchesBefore = await LaunchesAsync(bench);

        SessionInfoBody first = await owner.CreateSessionAsync(workspace, HostBench.Script(Call("c1", "count"), Call("c2", "count"), ModelScript.Say("Done.")));
        Assert.Equal(TurnOutcome.EndTurn, (await owner.PromptAsync(first.SessionId, "Count twice.").WaitAsync(Bound, Ct)).Outcome);
        McpLiveServer live = bench.Mcp.Live.Sessions[first.SessionId].Servers["fixture"];
        int pid = live.Pid!.Value;
        SessionInfoBody second = await owner.CreateSessionAsync(workspace, HostBench.Script(Call("c3", "count"), ModelScript.Say("Done.")));
        Assert.Equal(TurnOutcome.EndTurn, (await owner.PromptAsync(second.SessionId, "Count once.").WaitAsync(Bound, Ct)).Outcome);

        Assert.Equal(["1", "2", "1"], await TextsAsync(bench));
        Assert.Equal(2, await LaunchesAsync(bench) - launchesBefore);
        Assert.True(live.IsLive);

        await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(first.SessionId));
        await live.Ended.WaitAsync(Bound, Ct);

        Assert.False(live.IsLive);
        Assert.Contains((await bench.EventsAsync()).OfType<ContainmentExited>(), exited => exited.Pid == pid);
        Assert.False(bench.Mcp.Live.Sessions.ContainsKey(first.SessionId));
        Assert.True(bench.Mcp.Live.Sessions[second.SessionId].Servers["fixture"].IsLive);
    }

    [Fact]
    public async Task A_json_rpc_errors_message_reaches_the_model_as_the_servers_words_cut_to_2_KiB_with_its_code()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--error-message", "5000");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "fail", "allow", "read");

        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(Call("c1", "fail"), ModelScript.Say("Done.")));
        _ = await owner.PromptAsync(session.SessionId, "Fail.").WaitAsync(Bound, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        McpCalled called = Assert.Single(events.OfType<McpCalled>());
        Assert.True(called.IsError);
        OpFailed failed = Assert.Single(events.OfType<OpFailed>(), failed => failed.OperationId == called.OperationId);
        ToolReceipt receipt = await bench.ReceiptAsync(failed.ResultDigest);
        string text = receipt.Data.GetProperty("text").GetString()!;
        Assert.Equal("mcp:fixture", receipt.Data.GetProperty("source").GetString());
        Assert.StartsWith("The server answered with JSON-RPC error -32000: fail: AG1S-MCP-CANARY-7f3a ", text, StringComparison.Ordinal);
        Assert.EndsWith("m [cut at 2 KiB]\n", text, StringComparison.Ordinal);
        Assert.Equal(2048, text.Length - "The server answered with JSON-RPC error -32000: ".Length - " [cut at 2 KiB]\n".Length);

        // The server answered: the server stays live, and no failure is counted against it.
        Assert.Equal((true, 0), (bench.Mcp.Live.Sessions[session.SessionId].Servers["fixture"].IsLive, bench.Mcp.Live.Sessions[session.SessionId].Servers["fixture"].Failures));
    }

    [Fact]
    public async Task Every_kind_of_content_is_handled_on_purpose_and_none_but_text_is_shown()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--content");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "content", "allow", "read");

        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(Call("c1", "content"), ModelScript.Say("Done.")));
        _ = await owner.PromptAsync(session.SessionId, "Show it.").WaitAsync(Bound, Ct);

        Assert.Equal(
            "plain words\n"
            + "[image content, image/png, 12 characters of base64: kept whole in the response artifact, not shown]\n"
            + "[audio content, audio/wav, 8 characters of base64: kept whole in the response artifact, not shown]\n"
            + "[resource file:///notes.txt]\nresource words\n"
            + "[resource file:///blob.bin: binary, kept whole in the response artifact, not shown]\n"
            + "[resource link file:///linked.txt: not fetched, since AG1 Sharp reads no MCP resources]\n"
            + "[video content: not supported, kept in the response artifact, not shown]\n"
            + "[structured content, also given above as text; kept whole in the response artifact]",
            Assert.Single(await TextsAsync(bench)));
    }

    /// <summary>A response calling <paramref name="tool"/> of the server <c>fixture</c> with no arguments.</summary>
    internal static IReadOnlyList<Ag1.Contracts.Model.ModelEvent> Call(string id, string tool, string arguments = "{}") =>
        ModelScript.Call((id, "mcp_call", "{\"server\":\"fixture\",\"tool\":\"" + tool + "\",\"arguments\":\"" + arguments.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}"));

    /// <summary>The text each successful MCP call answered the model with, in order.</summary>
    internal static async Task<IReadOnlyList<string>> TextsAsync(HostBench bench)
    {
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        var calls = events.OfType<McpCalled>().Select(static called => called.OperationId).ToHashSet();
        var texts = new List<string>();
        foreach (OpSucceeded succeeded in events.OfType<OpSucceeded>().Where(succeeded => calls.Contains(succeeded.OperationId)))
        {
            texts.Add((await bench.ReceiptAsync(succeeded.ResultDigest)).Data.GetProperty("text").GetString()!.TrimEnd('\n'));
        }

        return texts;
    }

    internal static async Task<int> LaunchesAsync(HostBench bench) =>
        (await bench.EventsAsync()).OfType<ContainmentLaunched>().Count(static launched => string.Equals(Path.GetFileName(launched.ExecutablePath), "ag1s-mcpfixture.exe", StringComparison.OrdinalIgnoreCase));
}
