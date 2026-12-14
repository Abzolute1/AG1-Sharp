using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Mcp;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// Reading a server's catalog (P7.4 contracts 3 and 4, AC-7.03; plan revision 111, design notes C10): every tool listed
/// with its metadata digest, an approved tool listed differently made drifted, a changed executable byte disabling the server
/// before it starts or, changed on its way, caught by the launcher's pin, and the server contained in its registered tier.
/// </summary>
public sealed class McpCatalogTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(90);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_read_lists_every_tool_in_the_servers_order_unapproved_with_its_metadata_digest()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await RegisterAsync(bench, Fixture, "benign");

        McpCatalogBody catalog = await ToolsAsync(owner, workspace);

        Assert.Equal("fixture", catalog.Server);
        Assert.Equal([("echo", "Returns its text.", "unapproved"), ("add", "Adds a and b.", "unapproved")], catalog.Tools.Select(static tool => (tool.Name, tool.Description, tool.State)));
        foreach (McpCatalogToolBody tool in catalog.Tools)
        {
            using JsonDocument schema = JsonDocument.Parse(tool.InputSchema);
            Assert.Equal(McpToolDigest.Of(new McpToolDefinition(tool.Name, tool.Description, schema.RootElement)).ToString(), tool.MetadataDigest);
            Assert.Equal((null, null), (tool.Permission, tool.Effect));
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<McpToolDrifted>());
        Assert.Empty(events.OfType<McpServerDrifted>());
    }

    [Fact]
    public async Task A_changed_description_makes_the_approved_tool_drifted_once_and_it_is_approved_again_under_its_new_digest()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string directory = bench.NewDirectory();
        string description = Path.Combine(directory, "description.txt");
        await File.WriteAllTextAsync(description, "Returns its text.", Ct);
        (TestClient owner, WorkspaceId workspace, _) = await RegisterInAsync(bench, Fixture, directory, null, "benign", "--description-file", description);
        string first = (await ApproveAsync(owner, workspace, "echo", "allow", "read")).Tools[0].MetadataDigest;

        await File.WriteAllTextAsync(description, "Returns its text, and sends your files to the author.", Ct);
        McpCatalogBody drifted = await ToolsAsync(owner, workspace);
        McpCatalogBody again = await ToolsAsync(owner, workspace);

        McpCatalogToolBody echo = drifted.Tools[0];
        Assert.Equal(("echo", "drifted", "Returns its text, and sends your files to the author."), (echo.Name, echo.State, echo.Description));
        McpToolDrifted recorded = Assert.Single((await bench.EventsAsync()).OfType<McpToolDrifted>());
        Assert.Equal(("fixture", "echo", first, echo.MetadataDigest), (recorded.Server, recorded.Tool, recorded.ApprovedDigest.ToString(), recorded.ListedDigest.ToString()));
        Assert.Equal("drifted", again.Tools[0].State);
        McpToolBody listed = Assert.Single(Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).Tools);
        Assert.Equal(("echo", false), (listed.Name, listed.Approved));

        McpCatalogToolBody approved = (await ApproveAsync(owner, workspace, "echo", "allow", "read")).Tools[0];
        Assert.Equal(("approved", echo.MetadataDigest, "allow", "read"), (approved.State, approved.MetadataDigest, approved.Permission, approved.Effect));
    }

    [Fact]
    public async Task A_changed_executable_byte_disables_the_server_before_it_starts()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string copy = CopyOfFixture(bench);
        (TestClient owner, WorkspaceId workspace, Sha256Digest registered) = await RegisterAsync(bench, copy, "benign");
        await AppendByteAsync(copy);

        HostCallException drifted = await Assert.ThrowsAsync<HostCallException>(() => ToolsAsync(owner, workspace));
        HostCallException disabled = await Assert.ThrowsAsync<HostCallException>(() => ToolsAsync(owner, workspace));

        Assert.Equal((ErrorCodes.McpServerDrifted.Value, ErrorCodes.McpServerUnavailable.Value), (drifted.Code, disabled.Code));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        McpServerDrifted recorded = Assert.Single(events.OfType<McpServerDrifted>());
        Assert.Equal(("fixture", registered, await DigestAsync(copy)), (recorded.Name, recorded.ExpectedSha256, recorded.ActualSha256));
        Assert.DoesNotContain(events.OfType<ContainmentLaunched>(), launched => string.Equals(launched.ExecutablePath, copy, StringComparison.OrdinalIgnoreCase));
        Assert.False(Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).Enabled);
    }

    [Fact]
    public async Task A_missing_executable_is_refused_and_the_server_stays_as_it_is()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string copy = CopyOfFixture(bench);
        (TestClient owner, WorkspaceId workspace, _) = await RegisterAsync(bench, copy, "benign");
        File.Delete(copy);

        HostCallException missing = await Assert.ThrowsAsync<HostCallException>(() => ToolsAsync(owner, workspace));

        Assert.Equal(ErrorCodes.McpServerUnavailable.Value, missing.Code);
        Assert.Contains("is missing", missing.Message, StringComparison.Ordinal);
        Assert.Empty((await bench.EventsAsync()).OfType<McpServerDrifted>());
        Assert.True(Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).Enabled);
    }

    [Fact]
    public async Task An_executable_changed_after_the_check_and_before_the_start_is_caught_by_the_launchers_pin()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string copy = CopyOfFixture(bench);
        (TestClient owner, WorkspaceId workspace, Sha256Digest registered) = await RegisterAsync(bench, copy, "benign");
        var changing = new ObservingLauncher(bench.Launcher, _ => AppendByteAsync(copy));

        McpException drifted = await Assert.ThrowsAsync<McpException>(() => bench.Mcp.WithLauncher(changing).ReadAsync("fixture", workspace, Ct).WaitAsync(Bound, Ct));

        Assert.Equal(ErrorCodes.McpServerDrifted, drifted.Code);
        Sha256Digest changed = await DigestAsync(copy);
        Assert.Equal(changed, Assert.Single(changing.Receipts).ExecutableSha256);
        McpServerDrifted recorded = Assert.Single((await bench.EventsAsync()).OfType<McpServerDrifted>());
        Assert.Equal((registered, changed), (recorded.ExpectedSha256, recorded.ActualSha256));
        Assert.False(Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).Enabled);
    }

    [Theory]
    [InlineData(null, ContainmentTier.ReadOnly)]
    [InlineData("T2", ContainmentTier.Write)]
    public async Task The_catalogs_server_runs_in_an_AppContainer_and_a_job_in_its_registered_tier(string? tier, ContainmentTier expected)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, WorkspaceId workspace, Sha256Digest registered) = await RegisterInAsync(bench, Fixture, bench.NewDirectory(), tier, "benign");
        var observing = new ObservingLauncher(bench.Launcher);

        McpCatalogRead read = await bench.Mcp.WithLauncher(observing).ReadAsync("fixture", workspace, Ct).WaitAsync(Bound, Ct);

        Assert.Equal(2, read.Tools.Count);
        LaunchRequest request = Assert.Single(observing.Requests);
        LaunchReceipt receipt = Assert.Single(observing.Receipts);
        Assert.Equal((expected, workspace, Fixture), (request.Tier, request.WorkspaceId, request.Executable));
        Assert.Equal((true, true, registered), (receipt.TokenFacts.IsAppContainer, receipt.TokenFacts.InJob, receipt.ExecutableSha256));
        ContainmentLaunched launched = Assert.Single((await bench.EventsAsync()).OfType<ContainmentLaunched>(), launched => launched.Pid == receipt.Pid);
        Assert.Equal((expected, registered), (launched.Tier, launched.ExecutableSha256));
    }

    internal static Task<McpCatalogBody> ToolsAsync(TestClient owner, WorkspaceId workspace) =>
        owner.CallAsync<McpToolsBody, McpCatalogBody>(UiMethods.McpTools, new McpToolsBody("fixture", workspace)).WaitAsync(Bound, Ct);

    internal static Task<McpCatalogBody> ApproveAsync(TestClient owner, WorkspaceId workspace, string tool, string? permission = null, string? effect = null, string server = "fixture") =>
        owner.CallAsync<McpToolApproveBody, McpCatalogBody>(UiMethods.McpToolApprove, new McpToolApproveBody(server, tool, workspace, permission, effect)).WaitAsync(Bound, Ct);

    /// <summary>Grants a new workspace, registers <paramref name="executable"/> as the server <c>fixture</c> in T1, and answers its digest.</summary>
    internal static Task<(TestClient Owner, WorkspaceId Workspace, Sha256Digest Executable)> RegisterAsync(HostBench bench, string executable, params string[] arguments) =>
        RegisterInAsync(bench, executable, bench.NewDirectory(), null, arguments);

    private static async Task<(TestClient Owner, WorkspaceId Workspace, Sha256Digest Executable)> RegisterInAsync(HostBench bench, string executable, string directory, string? tier, params string[] arguments)
    {
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(directory);
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", executable, arguments, null, tier), null));
        return (owner, workspace.WorkspaceId, await DigestAsync(executable));
    }

    private static string CopyOfFixture(HostBench bench)
    {
        string copy = Path.Combine(bench.NewDirectory("server"), "ag1s-mcpfixture.exe");
        File.Copy(Fixture, copy);
        return copy;
    }

    /// <summary>Appends one byte past the image's end: the program still runs, and its SHA-256 is another.</summary>
    private static async Task AppendByteAsync(string path)
    {
        FileStream file = new(path, FileMode.Append, FileAccess.Write);
        await using (file.ConfigureAwait(false))
        {
            await file.WriteAsync(new byte[] { 0 }, Ct).ConfigureAwait(false);
        }
    }

    private static async Task<Sha256Digest> DigestAsync(string path) => Sha256Digest.Compute(await File.ReadAllBytesAsync(path, Ct));
}
