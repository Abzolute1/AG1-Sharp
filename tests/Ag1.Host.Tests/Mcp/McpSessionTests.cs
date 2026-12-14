using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// An MCP tool called from a session, end to end (P7.4 contract 5, AC-7.04, AC-7.05; plan revision 112, design notes
/// C11): the Host's own Kernel, port and launcher, the fixture started contained in the session's own scratch, the call sent once and
/// recorded with its artifact and the taint.
/// </summary>
public sealed class McpSessionTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_session_calls_an_approved_tool_of_the_contained_fixture_once_and_is_tainted_by_its_answer()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        const string Call = "{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"{\\\"text\\\":\\\"contained\\\"}\"}";
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(ModelScript.Call(("c1", "mcp_call", Call)), ModelScript.Say("Done.")));

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Echo it.");

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        McpCalled called = Assert.Single(events.OfType<McpCalled>());
        Assert.Equal(("fixture", "echo", false), (called.Server, called.Tool, called.IsError));
        Assert.Contains(events.OfType<SessionTainted>(), tainted => string.Equals(tainted.Source, "mcp:fixture", StringComparison.Ordinal) && tainted.OperationId == called.OperationId);
        Assert.Contains(events.OfType<ArtifactRecorded>(), recorded => recorded.OperationId == called.OperationId && string.Equals(recorded.Selector, "mcp.response", StringComparison.Ordinal) && recorded.Sha256 == called.ResponseSha256);
        Assert.Contains(events.OfType<ContainmentLaunched>(), launched => launched.SessionId == session.SessionId && string.Equals(launched.ExecutablePath, Fixture, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(events.OfType<OpSucceeded>(), succeeded => succeeded.OperationId == called.OperationId);
    }
}
