using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Mcp;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Mcp;

/// <summary>
/// <c>mcp_search</c> and <c>mcp_call</c> in a session (P7.4 contracts 4 and 5, AC-7.03 to AC-7.05; plan revision 112,
/// design notes C11): held back without servers; a call without a grant refused before it reaches any server; a
/// granted call decided by the grant's flags and sent once, its response an artifact, <c>mcp.called</c> and the taint between its
/// start and outcome, its result enveloped as the server's own.
/// </summary>
public sealed class McpToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(KernelBench Bench, ScriptedMcpServers Servers)> BenchAsync(params IReadOnlyList<ModelEvent>[] responses)
    {
        KernelBench bench = await KernelBench.CreateAsync(responses);
        var servers = new ScriptedMcpServers();
        bench.Mcp = servers;
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet] };
        return (bench, servers);
    }

    [Fact]
    public async Task Without_mcp_servers_the_session_is_not_offered_the_mcp_tools_and_a_call_is_an_unknown_tool()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\"}")), ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("call it", Ct);

        Assert.DoesNotContain(bench.Model.Requests[0].Tools, static tool => tool.Name is "mcp_search" or "mcp_call");
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("'mcp_call' is not a tool", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("mcp_search", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_without_the_owners_grant_is_refused_before_it_reaches_any_server()
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("call it", Ct);

        Assert.Contains(bench.Model.Requests[0].Tools, static tool => tool.Name is "mcp_call");
        Assert.Empty(servers.Calls);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(McpCalls.RefusedKind, Assert.Single(events.OfType<OpProposed>()).Kind);
        Assert.Equal(ErrorCodes.McpToolNotGranted.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Empty(events.OfType<McpCalled>());
        Assert.Contains("ag1s mcp approve fixture echo", Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_allowed_read_call_is_sent_once_and_its_response_call_record_and_taint_lie_between_start_and_outcome()
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"{\\\"text\\\": \\\"hi\\\"}\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        McpGrant grant = servers.Grant("fixture", "echo", "allow", "read");
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("call it", Ct);

        (OperationId operation, McpGrant sent, string arguments) = Assert.Single(servers.Calls);
        Assert.Equal((grant, "{\"text\":\"hi\"}"), (sent, arguments));
        Assert.Empty(bench.Presenter.Shown);
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int started = types.ToList().IndexOf(EventTypes.OpStarted);
        Assert.Equal([EventTypes.OpStarted, EventTypes.McpCalled, EventTypes.SessionTainted, EventTypes.OpSucceeded, EventTypes.ArtifactRecorded], types.Skip(started).Take(5), StringComparer.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        McpCalled called = Assert.Single(events.OfType<McpCalled>());
        McpCallResponse answer = ScriptedMcpServers.Text("echo: {\"text\":\"hi\"}");
        Assert.Equal(
            new McpCalled(operation, "fixture", "echo", grant.IdentityDigest, grant.MetadataDigest, Sha256Digest.Compute("{\"text\":\"hi\"}"u8), answer.ResponseSha256, false),
            called);
        ArtifactRecorded artifact = Assert.Single(events.OfType<ArtifactRecorded>(), static recorded => string.Equals(recorded.Selector, "mcp.response", StringComparison.Ordinal));
        Assert.Equal((answer.ResponseSha256, (long)answer.Response.Length, operation), (artifact.Sha256, artifact.Bytes, artifact.OperationId!.Value));
        Assert.Equal(new SessionTainted("mcp:fixture", operation), Assert.Single(events.OfType<SessionTainted>()));
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(result.IsError);
        Assert.StartsWith("<untrusted source=\"mcp:fixture\"", result.Content, StringComparison.Ordinal);
        Assert.Contains("echo: {\"text\":\"hi\"}", result.Content, StringComparison.Ordinal);
        Assert.Empty(events.OfType<SessionWorkspaceMutated>());
    }

    [Theory]
    [InlineData("ask", "read")]
    [InlineData("allow", "unknown")]
    [InlineData("allow", "consequential")]
    public async Task A_call_the_owner_said_to_ask_about_or_of_any_effect_asks_even_in_autonomous_mode_with_an_allow_rule(string permission, string effect)
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        McpGrant grant = servers.Grant("fixture", "echo", permission, effect);
        await bench.SetModeAsync(SessionMode.Autonomous);
        await PolicyStore.AddRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, new PolicyRule("mcp_call", []), Ct);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("call it", Ct);

        ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Assert.Equal([AskReason.McpTool], shown.Reasons);
        Assert.Equal(
            [("Server", "fixture", false), ("Tool", "echo", false), ("Arguments", "{}", false), ("Effect", effect, true), ("Permission", permission, true),
                ("Server identity", grant.IdentityDigest.ToString(), true), ("Metadata digest", grant.MetadataDigest.ToString(), true)],
            shown.Fields.Select(static field => (field.Label, field.Value, field.Detail)));
        Assert.Empty(servers.Calls);
    }

    [Fact]
    public async Task A_call_to_a_server_in_T2_counts_as_changing_the_workspace_after_its_outcome()
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"writer\",\"tool\":\"save\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        _ = servers.Grant("writer", "save", "allow", "write", ContainmentTier.Write);
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("save it", Ct);

        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int outcome = types.ToList().IndexOf(EventTypes.OpSucceeded);
        Assert.Equal([EventTypes.ArtifactRecorded, EventTypes.SessionWorkspaceMutated], types.Skip(outcome + 1).Take(2), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(SessionMode.Standard, "ask")]
    [InlineData(SessionMode.FullAccess, "run")]
    [InlineData(SessionMode.Interactive, "deny")]
    public async Task A_call_to_a_server_that_runs_with_the_users_full_rights_is_a_command_with_full_rights_whatever_its_tools_effect(SessionMode mode, string expected)
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"docker\",\"tool\":\"list\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        _ = servers.Grant("docker", "list", "allow", "read", ContainmentTier.HostControl);
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers, ContainmentTier.HostControl] };
        await bench.SetModeAsync(mode);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("list them", Ct);

        // Asked as running a program as the user (2026-12-03): the full-rights question in Standard, nothing in Full access, never in
        // Locked down; a read tool's effect does not make it a read.
        string decided = bench.Presenter.Shown.Count == 1 ? "ask" : servers.Calls.Count == 1 ? "run" : "deny";
        Assert.Equal(expected, decided);
        if (string.Equals(expected, "ask", StringComparison.Ordinal))
        {
            Assert.Equal([AskReason.FullRights], Assert.Single(bench.Presenter.Shown).Reasons);
            Assert.Empty(servers.Calls);
        }
    }

    [Fact]
    public async Task A_servers_error_and_a_refusal_of_the_host_fail_the_call_with_their_codes()
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(
            ModelScript.Call(("c1", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\"}")),
            ModelScript.Call(("c2", "mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"{\\\"n\\\":2}\"}")),
            ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        _ = servers.Grant("fixture", "echo", "allow", "read");
        int calls = 0;
        servers.Answer = (_, _) => ++calls == 1 ? ScriptedMcpServers.Text("no such file", isError: true) : throw new Ag1Exception(ErrorCodes.McpToolDrifted, "the tool changed");
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("call it", Ct);

        Assert.Equal([ErrorCodes.McpServerError.Value, ErrorCodes.McpToolDrifted.Value], (await bench.EventsAsync(session.SessionId)).OfType<OpFailed>().Select(static failed => failed.ErrorCode), StringComparer.Ordinal);
        ToolResultMessage error = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(error.IsError);
        Assert.Contains("no such file", error.Content, StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<McpCalled>());
    }

    [Fact]
    public async Task A_search_lists_at_most_16_tools_cuts_descriptions_filters_by_query_and_taints_for_each_server_read()
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(
            ModelScript.Call(("c1", "mcp_search", "{}")),
            ModelScript.Call(("c2", "mcp_search", "{\"query\":\"TOOL-03\"}")),
            ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        servers.Listings.Add(new McpServerListing("fixture", ContainmentTier.ReadOnly, [.. Enumerable.Range(1, 20).Select(static n => new McpCallableTool($"tool-{n:00}", (n == 1 ? new string('d', 600) : $"Does {n}."), "{\"type\":\"object\"}", "allow", "read"))], 2));
        servers.Listings.Add(new McpServerListing("networked", ContainmentTier.WriteNet, [], 0, "it runs with the network (T3): search it by name"));
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("find tools", Ct);

        string all = Assert.Single(bench.Model.Requests[1].ToolResults()).Content;
        Assert.StartsWith("<untrusted source=\"mcp:fixture:catalog\"", all, StringComparison.Ordinal);
        Assert.Contains("- tool-16 ", all, StringComparison.Ordinal);
        Assert.DoesNotContain("- tool-17 ", all, StringComparison.Ordinal);
        Assert.Contains("4 more tools match and are not shown", all, StringComparison.Ordinal);
        Assert.Contains(new string('d', 499) + "…", all, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('d', 500), all, StringComparison.Ordinal);
        Assert.Contains("2 more await the owner's approval", all, StringComparison.Ordinal);
        Assert.Contains("server networked: not read, because it runs with the network (T3): search it by name", all, StringComparison.Ordinal);
        string filtered = bench.Model.Requests[2].ToolResults()[^1].Content;
        Assert.Contains("- tool-03 ", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("- tool-04 ", filtered, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(["mcp:fixture", "mcp:fixture"], events.OfType<SessionTainted>().Select(static tainted => tainted.Source), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_named_search_of_a_T3_server_is_decided_in_its_tier()
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_search", "{\"server\":\"networked\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        servers.Listings.Add(new McpServerListing("networked", ContainmentTier.WriteNet, [], 0));
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("find tools", Ct);

        ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(ContainmentTier.WriteNet, shown.Tier);
        Assert.Equal([AskReason.NetworkTier], shown.Reasons);
    }

    [Theory]
    [InlineData(true, "TaintedEgress")]
    [InlineData(false, null)]
    public async Task An_http_servers_call_carries_the_egress_and_is_asked_about_in_a_tainted_session(bool tainted, string? reason)
    {
        (KernelBench bench, ScriptedMcpServers servers) = await BenchAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"remote\",\"tool\":\"echo\"}")), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        _ = servers.Grant("remote", "echo", "allow", "read", ContainmentTier.None, transport: "http");
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();
        if (tainted)
        {
            await bench.AppendToSessionAsync(session.SessionId, new SessionTainted("web:https://example.com", null));
        }

        _ = await session.PromptAsync("call it", Ct);

        // F-2 (plan revision 113, C12): every HTTP call can carry data out, so a tainted session is asked first.
        Assert.Equal(reason is null ? [] : [Enum.Parse<AskReason>(reason)], bench.Presenter.Shown.SelectMany(static shown => shown.Reasons));
        Assert.Equal(tainted ? 0 : 1, servers.Calls.Count);
    }

    [Fact]
    public void A_calls_digest_binds_the_servers_identity_the_tools_metadata_and_the_arguments()
    {
        var grant = new McpGrant("fixture", "echo", Sha256Digest.Compute("identity"u8), Sha256Digest.Compute("metadata"u8), "allow", "read", "stdio", ContainmentTier.ReadOnly);
        Sha256Digest digest = McpCalls.CommandDigest(grant, "{\"text\":\"hi\"}"u8);

        Assert.NotEqual(digest, McpCalls.CommandDigest(grant with { IdentityDigest = Sha256Digest.Compute("other"u8) }, "{\"text\":\"hi\"}"u8));
        Assert.NotEqual(digest, McpCalls.CommandDigest(grant with { MetadataDigest = Sha256Digest.Compute("other"u8) }, "{\"text\":\"hi\"}"u8));
        Assert.NotEqual(digest, McpCalls.CommandDigest(grant, "{\"text\":\"ho\"}"u8));
        Assert.NotEqual(digest, McpCalls.CommandDigest(grant with { Server = "other" }, "{\"text\":\"hi\"}"u8));
        Assert.NotEqual(digest, McpCalls.CommandDigest(grant with { Tool = "other" }, "{\"text\":\"hi\"}"u8));
        Assert.Equal(digest, McpCalls.CommandDigest(grant with { Permission = "ask" }, "{\"text\":\"hi\"}"u8));
    }
}
