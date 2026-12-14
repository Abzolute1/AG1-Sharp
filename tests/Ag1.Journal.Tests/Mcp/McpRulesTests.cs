using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Mcp;

/// <summary>
/// The MCP projections of journal schema 9 (P7.4 contracts 3, 4 and 10; plan revision 109, design notes C8): a
/// registration's definition canonical and digested, a registration again removing its tools' rows, a drifted server disabled
/// with its rows kept, a tool approved and drifted as the events say, every refusal, and the rebuild agreeing.
/// </summary>
public sealed class McpRulesTests : OpenJournalTest
{
    private static readonly Sha256Digest Echo = Sha256Digest.Compute("echo metadata"u8);
    private static readonly Sha256Digest Echo2 = Sha256Digest.Compute("echo metadata, changed"u8);

    [Fact]
    public async Task A_server_is_registered_its_tool_approved_and_a_registration_again_removes_the_tools_rows()
    {
        await AppendAsync(Registered("fixture", "stdio"));
        await AppendAsync(new McpToolApproved("fixture", "echo", Echo, "ask", "read"));
        await AppendAsync(new McpToolApproved("fixture", "echo", Echo, "allow", "read"));

        McpServerRow server = Assert.Single(await ServersAsync());
        Assert.Equal(("fixture", "stdio", true), (server.Name, server.Transport, server.Enabled));
        Assert.Equal(Definition("fixture", "stdio"), server.Definition);
        McpToolRow tool = Assert.Single(await ToolsAsync());
        Assert.Equal(("echo", Echo, "allow", "read", true), (tool.Tool, tool.MetadataDigest, tool.Permission, tool.Effect, tool.Approved));

        await AppendAsync(Registered("fixture", "http"));

        Assert.Equal(("http", true), (Assert.Single(await ServersAsync()).Transport, Assert.Single(await ServersAsync()).Enabled));
        Assert.Empty(await ToolsAsync());
        Journal.Verify();
    }

    [Fact]
    public async Task A_drifted_server_is_disabled_its_rows_kept_and_nothing_more_approved_on_it()
    {
        await AppendAsync(Registered("fixture", "stdio"));
        await AppendAsync(new McpToolApproved("fixture", "echo", Echo, "ask", "read"));

        await RefusedAsync(new McpServerDrifted("fixture", Echo, Echo));
        await AppendAsync(new McpServerDrifted("fixture", Echo, Echo2));

        Assert.False(Assert.Single(await ServersAsync()).Enabled);
        Assert.True(Assert.Single(await ToolsAsync()).Approved);
        await RefusedAsync(new McpServerDrifted("fixture", Echo, Echo2));
        await RefusedAsync(new McpToolApproved("fixture", "add", Echo, "ask", "read"));

        // Registered again, it is enabled with no tool approved.
        await AppendAsync(Registered("fixture", "stdio"));
        Assert.True(Assert.Single(await ServersAsync()).Enabled);
        Assert.Empty(await ToolsAsync());
        Journal.Verify();
    }

    [Fact]
    public async Task A_tool_drifts_from_the_digest_it_was_approved_under_and_only_from_that()
    {
        await AppendAsync(Registered("fixture", "stdio"));
        await AppendAsync(new McpToolApproved("fixture", "echo", Echo, "ask", "read"));

        await RefusedAsync(new McpToolDrifted("fixture", "echo", Echo2, Echo));
        await RefusedAsync(new McpToolDrifted("fixture", "echo", Echo, Echo));
        await RefusedAsync(new McpToolDrifted("fixture", "add", Echo, Echo2));
        await AppendAsync(new McpToolDrifted("fixture", "echo", Echo, Echo2));

        McpToolRow drifted = Assert.Single(await ToolsAsync());
        Assert.Equal((false, Echo), (drifted.Approved, drifted.MetadataDigest));
        await RefusedAsync(new McpToolDrifted("fixture", "echo", Echo, Echo2));

        // Approved again under its new metadata.
        await AppendAsync(new McpToolApproved("fixture", "echo", Echo2, "deny", "consequential"));
        Assert.Equal((true, Echo2, "deny"), (Assert.Single(await ToolsAsync()).Approved, Assert.Single(await ToolsAsync()).MetadataDigest, Assert.Single(await ToolsAsync()).Permission));
        Journal.Verify();
    }

    [Theory]
    [InlineData("Fixture")]
    [InlineData("1fixture")]
    [InlineData("")]
    [InlineData("a-name-that-is-thirty-three-chars")]
    [InlineData("fix ture")]
    public async Task A_name_that_is_not_a_servers_is_refused(string name)
    {
        string definition = "{\"name\":\"" + name + "\",\"transport\":\"stdio\"}";

        await RefusedAsync(new McpServerRegistered(name, definition, Sha256Digest.Compute(Encoding.UTF8.GetBytes(definition))));
    }

    [Fact]
    public async Task A_name_of_thirty_two_characters_is_taken()
    {
        await AppendAsync(Registered("a-name-that-is-thirty-two-chars0", "stdio"));

        Assert.Single(await ServersAsync());
    }

    [Theory]
    [InlineData("{ \"name\":\"fixture\",\"transport\":\"stdio\"}")]
    [InlineData("{\"transport\":\"stdio\",\"name\":\"fixture\"}")]
    [InlineData("{\"name\":\"other\",\"transport\":\"stdio\"}")]
    [InlineData("{\"name\":\"fixture\",\"transport\":\"sse\"}")]
    [InlineData("{\"name\":\"fixture\",\"transport\":1}")]
    [InlineData("{\"name\":\"fixture\"}")]
    [InlineData("[\"fixture\"]")]
    public async Task A_definition_that_is_not_canonical_or_does_not_name_the_server_and_a_transport_is_refused(string definition) =>
        await RefusedAsync(new McpServerRegistered("fixture", definition, Sha256Digest.Compute(Encoding.UTF8.GetBytes(definition))));

    [Fact]
    public async Task An_identity_digest_that_is_not_the_definitions_is_refused() =>
        await RefusedAsync(new McpServerRegistered("fixture", Definition("fixture", "stdio"), Echo));

    [Theory]
    [InlineData("echo", "ask", "read", true)]
    [InlineData("", "ask", "read", false)]
    [InlineData("echo", "maybe", "read", false)]
    [InlineData("echo", "ask", "delete", false)]
    [InlineData("echo", "Ask", "read", false)]
    public async Task A_tools_approval_needs_its_name_a_permission_and_an_effect(string tool, string permission, string effect, bool taken)
    {
        await AppendAsync(Registered("fixture", "stdio"));
        var approved = new McpToolApproved("fixture", tool, Echo, permission, effect);

        if (taken)
        {
            await AppendAsync(approved);
        }
        else
        {
            await RefusedAsync(approved);
        }

        Assert.Equal(taken ? 1 : 0, (await ToolsAsync()).Count);
    }

    [Fact]
    public async Task Nothing_is_approved_or_drifted_on_a_server_never_registered()
    {
        await RefusedAsync(new McpToolApproved("ghost", "echo", Echo, "ask", "read"));
        await RefusedAsync(new McpServerDrifted("ghost", Echo, Echo2));
        Assert.Empty(await ServersAsync());
    }

    [Fact]
    public async Task Rows_that_differ_from_the_events_are_noticed_by_the_rebuild()
    {
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            _ = await PolicyStream.AppendAsync(journal, writer, Registered("fixture", "stdio"));
            _ = await PolicyStream.AppendAsync(journal, writer, new McpToolApproved("fixture", "echo", Echo, "ask", "read"));
        }

        Assert.True(journal.Verify().IsValid);
        using var tamper = new Tamper(journal);
        tamper.SetMcpToolPermission("allow");
        JournalVerification tool = journal.Verify();
        tamper.SetMcpToolPermission("ask");
        tamper.SetMcpServerState("disabled");
        JournalVerification server = journal.Verify();

        Assert.Equal(ErrorCodes.ProjectionMismatch, tool.FailureCode);
        Assert.Contains("table mcp_tools differs", tool.Detail, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ProjectionMismatch, server.FailureCode);
        Assert.Contains("table mcp_servers differs", server.Detail, StringComparison.Ordinal);
    }

    private static string Definition(string name, string transport) => "{\"name\":\"" + name + "\",\"transport\":\"" + transport + "\"}";

    private static McpServerRegistered Registered(string name, string transport)
    {
        string definition = Definition(name, transport);
        return new McpServerRegistered(name, definition, Sha256Digest.Compute(Encoding.UTF8.GetBytes(definition)));
    }

    private async Task AppendAsync(EventPayload payload) => _ = await PolicyStream.AppendAsync(Journal, Writer, payload);

    private async Task RefusedAsync(EventPayload payload)
    {
        JournalException refused = await Assert.ThrowsAsync<JournalException>(() => PolicyStream.AppendAsync(Journal, Writer, payload));
        Assert.Contains(refused.Code, (ErrorCode[])[ErrorCodes.PayloadInvalid, ErrorCodes.PreconditionViolated]);
    }

    private async Task<IReadOnlyList<McpServerRow>> ServersAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListMcpServersAsync(Ct);
    }

    private async Task<IReadOnlyList<McpToolRow>> ToolsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListMcpToolsAsync(Ct);
    }
}
