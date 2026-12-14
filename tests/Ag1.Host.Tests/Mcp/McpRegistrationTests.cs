using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// Registering an MCP server (P7.4 contract 3; plan revision 110, design notes C9): checked in full before the owner
/// is asked, the executable's SHA-256 read through its final path, the question showing the name and transport with the rest under
/// Details, and an approval recording exactly the definition shown; a denial records nothing, and only an owner may register.
/// </summary>
public sealed class McpRegistrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task An_approved_stdio_registration_records_the_definition_shown_with_the_executables_digest()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["FIXTURE_TOKEN"] = "mcp.fixture" };

        McpServerBody registered = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign"], variables, "T1"), null));

        var expected = new McpStdioDefinition("fixture", Fixture, Sha256Digest.Compute(await File.ReadAllBytesAsync(Fixture, Ct)), ["benign"], variables, ContainmentTier.ReadOnly);
        Assert.Equal(("fixture", "stdio", true, expected.IdentityDigest().ToString()), (registered.Name, registered.Transport, registered.Enabled, registered.IdentityDigest));
        Assert.Empty(registered.Tools);
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.McpRegister, asked.Subject);
        Assert.Equal(
            [("Server", "fixture", false), ("Transport", "stdio: a program the Host starts contained, in tier T1", false),
                ("Runs", Fixture + " benign, contained in T1 (reads the workspace, writes nothing of it, no network), in the session's scratch directory", false), ("Executable", Fixture, true),
                ("Executable SHA-256", expected.ExecutableSha256.ToString(), true), ("Argument 1", "benign", true), ("Variable FIXTURE_TOKEN", "from the vault: mcp.fixture", true),
                ("Working directory", "the session's scratch directory", true),
                ("Environment", "the containment's own block and only the variables above, their values from the vault", true),
                ("Lifecycle", "ended after 600 s unused; a call may go 60 s without word (progress starts it again) and take at most 300 s", true),
                ("Identity", expected.IdentityDigest().ToString(), true)],
            asked.Fields.Select(static field => (field.Label, field.Value, field.Detail ?? false)));
        Assert.Equal(ControlDigests.Mcp(ApprovalSubjects.McpRegister, "fixture", expected.IdentityDigest()), asked.ActionDigest);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        McpServerRegistered recorded = Assert.Single(events.OfType<McpServerRegistered>());
        Assert.Equal(asked.ApprovalId, Assert.Single(events.OfType<ApprovalControlConsumed>()).ApprovalId);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(expected.Canonical()), recorded.Definition);
        McpServerBody listed = Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers);
        Assert.Equal((registered.Name, registered.Transport, registered.Enabled, registered.IdentityDigest), (listed.Name, listed.Transport, listed.Enabled, listed.IdentityDigest));
        Assert.Empty(listed.Tools);
    }

    [Fact]
    public async Task An_http_registration_shows_its_endpoint_and_the_vaults_headers_by_reference()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        McpServerBody registered = await owner.CallAsync<McpRegisterBody, McpServerBody>(
            UiMethods.McpRegister,
            new McpRegisterBody(null, new McpHttpBody("remote", "https://mcp.example.com/rpc", [new McpHeaderBody("Authorization", "mcp.remote", "Bearer ")])));

        Assert.Equal(("remote", "http"), (registered.Name, registered.Transport));
        Assert.Equal(
            [("Server", "remote"), ("Transport", "http: reached through the Host's egress, by https only"), ("Endpoint", "https://mcp.example.com/rpc"), ("Header Authorization", "from the vault: mcp.remote, after \"Bearer \""),
                ("Lifecycle", "ended after 600 s unused; a call may go 60 s without word (progress starts it again) and take at most 300 s")],
            Assert.Single(owner.ControlQuestions).Fields.SkipLast(1).Select(static field => (field.Label, field.Value)));
    }

    [Fact]
    public async Task A_denied_registration_records_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny, asked.DisplayDigests());

        _ = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, [], null, null), null)));

        Assert.Empty((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers);
        Assert.Empty((await bench.EventsAsync()).OfType<McpServerRegistered>());
    }

    [Fact]
    public async Task A_registration_that_breaks_a_rule_is_refused_before_anything_is_asked()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        McpRegisterBody[] refused =
        [
            new(null, null),
            new(new McpStdioBody("fixture", Fixture, [], null, null), new McpHttpBody("fixture", "https://mcp.example.com/", null)),
            new(new McpStdioBody("Fixture", Fixture, [], null, null), null),
            new(new McpStdioBody("fixture", "ag1s-mcpfixture.exe", [], null, null), null),
            new(new McpStdioBody("fixture", Path.GetRelativePath(Environment.CurrentDirectory, Fixture), [], null, null), null),
            new(new McpStdioBody("fixture", Path.Combine(AppContext.BaseDirectory, "probe", "missing.exe"), [], null, null), null),
            new(new McpStdioBody("fixture", Fixture, ["a\0b"], null, null), null),
            new(new McpStdioBody("fixture", Fixture, [], new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_TIER"] = "x" }, null), null),
            new(new McpStdioBody("fixture", Fixture, [], new Dictionary<string, string>(StringComparer.Ordinal) { ["BAD-NAME"] = "x" }, null), null),
            new(new McpStdioBody("fixture", Fixture, [], new Dictionary<string, string>(StringComparer.Ordinal) { ["TOKEN"] = string.Empty }, null), null),
            new(new McpStdioBody("fixture", Fixture, [], null, "T5"), null),
            new(new McpStdioBody("fixture", Fixture, [], null, "t1"), null),
            new(null, new McpHttpBody("remote", "http://mcp.example.com/", null)),
            new(null, new McpHttpBody("remote", "https://user@mcp.example.com/", null)),
            new(null, new McpHttpBody("remote", "not a url", null)),
            new(null, new McpHttpBody("remote", "https://mcp.example.com/", [new McpHeaderBody("Bad Header", "ref", null)])),
            new(null, new McpHttpBody("remote", "https://mcp.example.com/", [new McpHeaderBody("Authorization", "ref", "Bearer\r\n")])),
            new(null, new McpHttpBody("remote", "https://mcp.example.com/", [new McpHeaderBody("Authorization", "mcp/remote", null)])),
            new(new McpStdioBody("fixture", Fixture, [], new Dictionary<string, string>(StringComparer.Ordinal) { ["TOKEN"] = "Upper.Case" }, null), null),
        ];

        foreach (McpRegisterBody body in refused)
        {
            HostCallException failed = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, body));
            Assert.True(string.Equals("AG1-MCP-015", failed.Code, StringComparison.Ordinal), $"{body}: {failed.Code} {failed.Message}");
        }

        Assert.Empty(owner.ControlQuestions);
    }

    [Fact]
    public async Task Only_an_owner_registers_and_anyone_lists()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, [], null, null), null)));

        Assert.Equal(Ag1.Domain.Errors.ErrorCodes.RoleNotPermitted.Value, refused.Code);

        // The role is refused before anything of the body is read: an invalid body is refused for the role, not for itself.
        HostCallException invalid = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("Fixture", "relative.exe", [], null, null), null)));
        Assert.Equal(Ag1.Domain.Errors.ErrorCodes.RoleNotPermitted.Value, invalid.Code);
        Assert.Empty((await automation.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers);
    }
}
