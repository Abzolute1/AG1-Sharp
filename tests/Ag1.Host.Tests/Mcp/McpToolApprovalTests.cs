using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// A tool's approval (P7.4 contract 4; plan revision 111, design notes C10): asked over the catalog read afresh, its
/// question showing the server, the tool and its trust with the server's own words under Details, bound to the tool's metadata
/// digest and trust; a denial records nothing; every refusal comes before the question, and a malformed trust word before any start.
/// </summary>
public sealed class McpToolApprovalTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task An_approval_asks_with_the_tools_trust_bound_to_its_digest_and_records_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        string identity = Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).IdentityDigest;

        McpCatalogBody catalog = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");

        McpCatalogToolBody echo = catalog.Tools[0];
        Assert.Equal(("echo", "approved", "allow", "read"), (echo.Name, echo.State, echo.Permission, echo.Effect));
        Assert.Equal("unapproved", catalog.Tools[1].State);
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions, static question => string.Equals(question.Subject, ApprovalSubjects.McpTool, StringComparison.Ordinal));
        Assert.Equal(
            [("Server", "fixture", false), ("Tool", "echo", false), ("Permission", "allow", false), ("Effect", "read", false),
                ("Description (the server's own words)", "Returns its text.", true), ("Input schema", echo.InputSchema, true), ("Metadata digest", echo.MetadataDigest, true),
                ("Server identity", identity, true)],
            asked.Fields.Select(static field => (field.Label, field.Value, field.Detail ?? false)));
        Sha256Digest metadata = Sha256Digest.Parse(echo.MetadataDigest);
        Assert.Equal(ControlDigests.Mcp(ApprovalSubjects.McpTool, "fixture", ControlDigests.McpToolTrust("echo", metadata, "allow", "read")), asked.ActionDigest);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        McpToolApproved recorded = Assert.Single(events.OfType<McpToolApproved>());
        Assert.Equal(("fixture", "echo", metadata, "allow", "read"), (recorded.Server, recorded.Tool, recorded.MetadataDigest, recorded.Permission, recorded.Effect));
        Assert.Contains(events.OfType<ApprovalControlConsumed>(), consumed => consumed.ApprovalId == asked.ApprovalId);
        McpToolBody listed = Assert.Single(Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).Tools);
        Assert.Equal(new McpToolBody("echo", "allow", "read", true), listed);
    }

    [Theory]
    [InlineData(null, "ask", "unknown; every call still asks")]
    [InlineData("consequential", "ask", "consequential; every call still asks")]
    [InlineData("write", "ask", "write")]
    public async Task The_defaults_are_ask_and_unknown_and_an_effect_that_always_asks_says_so(string? effect, string permission, string shown)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");

        McpCatalogToolBody add = (await McpCatalogTests.ApproveAsync(owner, workspace, "add", null, effect)).Tools[1];

        Assert.Equal(("add", permission, effect ?? "unknown"), (add.Name, add.Permission, add.Effect));
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions, static question => string.Equals(question.Subject, ApprovalSubjects.McpTool, StringComparison.Ordinal));
        Assert.Equal([("Permission", permission), ("Effect", shown)], asked.Fields.Skip(2).Take(2).Select(static field => (field.Label, field.Value)));
    }

    [Fact]
    public async Task A_denied_approval_records_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny, asked.DisplayDigests());

        _ = await Assert.ThrowsAsync<HostCallException>(() => McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read"));

        Assert.Empty((await bench.EventsAsync()).OfType<McpToolApproved>());
        Assert.Empty(Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).Tools);
    }

    [Fact]
    public async Task An_unlisted_tool_an_unknown_server_and_an_http_server_offline_are_refused_without_a_question()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(null, new McpHttpBody("remote", "https://mcp.example.com/rpc", null)));
        int asked = owner.ControlQuestions.Count;

        HostCallException unlisted = await Assert.ThrowsAsync<HostCallException>(() => McpCatalogTests.ApproveAsync(owner, workspace, "delete_everything"));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpToolsBody, McpCatalogBody>(UiMethods.McpTools, new McpToolsBody("nobody", workspace)));
        HostCallException http = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpToolsBody, McpCatalogBody>(UiMethods.McpTools, new McpToolsBody("remote", workspace)));

        // An http server is reached through the Host's egress, which an offline Host refuses before any connection (C12).
        Assert.Equal((ErrorCodes.McpToolUnlisted.Value, ErrorCodes.McpServerUnavailable.Value, ErrorCodes.OfflineViolation.Value), (unlisted.Code, unknown.Code, http.Code));
        Assert.Equal(asked, owner.ControlQuestions.Count);
        Assert.Empty((await bench.EventsAsync()).OfType<McpToolApproved>());
    }

    [Theory]
    [InlineData("always", null)]
    [InlineData(null, "harmless")]
    [InlineData("Allow", "read")]
    public async Task A_word_outside_the_trust_words_is_refused_before_the_server_is_looked_up_or_started(string? permission, string? effect)
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());

        // No server is registered: the words are refused first, so the answer is not that the server is unknown.
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpToolApproveBody, McpCatalogBody>(UiMethods.McpToolApprove, new McpToolApproveBody("fixture", "echo", workspace.WorkspaceId, permission, effect)));

        Assert.Equal(ErrorCodes.McpTrustInvalid.Value, refused.Code);
    }

    [Fact]
    public async Task A_variable_the_vault_does_not_hold_is_refused_before_the_server_starts()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["FIXTURE_TOKEN"] = "mcp.absent" };
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign"], variables, null), null));

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => McpCatalogTests.ToolsAsync(owner, workspace.WorkspaceId));

        Assert.Equal(ErrorCodes.SecretUnavailable.Value, refused.Code);
        Assert.DoesNotContain((await bench.EventsAsync()).OfType<ContainmentLaunched>(), launched => string.Equals(launched.ExecutablePath, Fixture, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Only_an_owner_reads_a_catalog_or_approves_a_tool()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        HostCallException tools = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpToolsBody, McpCatalogBody>(UiMethods.McpTools, new McpToolsBody("fixture", workspace)));
        HostCallException approve = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpToolApproveBody, McpCatalogBody>(UiMethods.McpToolApprove, new McpToolApproveBody("fixture", "echo", workspace, "allow", "read")));

        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.RoleNotPermitted.Value), (tools.Code, approve.Code));
        Assert.DoesNotContain((await bench.EventsAsync()).OfType<ContainmentLaunched>(), launched => string.Equals(launched.ExecutablePath, Fixture, StringComparison.OrdinalIgnoreCase));
    }
}
