using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// What a settings page needs of the MCP servers without asking at intervals (2026-12-03): <c>mcp.changed</c> when a server is added,
/// tested, has a tool approved, or is removed; a server being added tested before it is saved, storing and recording nothing, and refused
/// when it names a stored key; and a tool of an HTTP server approved from a client that names no workspace, through the same question.
/// </summary>
public sealed class McpChangesTests : IAsyncDisposable
{
    private const string Endpoint = "https://mcp.example.com/rpc";
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private readonly FixtureServer _server = new();
    private readonly McpHttpServer _mcp = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task Adding_testing_approving_and_removing_a_server_are_each_announced_and_a_tool_is_approved_with_no_workspace()
    {
        await using HostBench bench = await StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();

        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(null, new McpHttpBody("remote", Endpoint))).WaitAsync(Bound, Ct);
        McpTestResultBody tested = await owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("remote")).WaitAsync(Bound, Ct);
        McpCatalogBody approved = await owner.CallAsync<McpToolApproveBody, McpCatalogBody>(UiMethods.McpToolApprove, new McpToolApproveBody("remote", "echo", Permission: "allow", Effect: "read")).WaitAsync(Bound, Ct);
        _ = await owner.CallAsync<McpRemoveBody, McpListBody>(UiMethods.McpRemove, new McpRemoveBody("remote")).WaitAsync(Bound, Ct);
        await owner.WaitForAsync<McpChangedBody>(UiMethods.McpChanged, static changed => string.Equals(changed.Change, McpChanges.Removed, StringComparison.Ordinal));

        Assert.True(tested.Ok);
        Assert.Equal([("echo", "approved", "allow")], approved.Tools.Select(static tool => (tool.Name, tool.State, tool.Permission)));
        string[] changes = [.. owner.EventsOf<McpChangedBody>(UiMethods.McpChanged).Where(static changed => string.Equals(changed.Server, "remote", StringComparison.Ordinal)).Select(static changed => changed.Change).Where(static change => !string.Equals(change, McpChanges.State, StringComparison.Ordinal))];
        Assert.Equal([McpChanges.Added, McpChanges.Tested, McpChanges.Approved, McpChanges.Tested, McpChanges.Removed], changes);
    }

    [Fact]
    public async Task A_server_being_added_is_tested_before_it_is_saved_and_nothing_of_it_is_kept()
    {
        await using HostBench bench = await StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        var candidate = new McpRegisterBody(null, new McpHttpBody("trial", Endpoint));

        McpTestResultBody tested = await owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("trial", Candidate: candidate)).WaitAsync(Bound, Ct);
        McpListBody listed = await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody());
        HostCallException keyed = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpTestBody, McpTestResultBody>(
            UiMethods.McpTest,
            new McpTestBody("trial", Candidate: new McpRegisterBody(null, new McpHttpBody("trial", Endpoint, [new McpHeaderBody("Authorization", "mcp.remote", "Bearer ")])))).WaitAsync(Bound, Ct));
        HostCallException misnamed = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("other", Candidate: candidate)).WaitAsync(Bound, Ct));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        HostCallException notOwner = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("trial", Candidate: candidate)).WaitAsync(Bound, Ct));

        Assert.True(tested.Ok, tested.Summary);
        Assert.Equal([("echo", "unapproved")], tested.Tools.Select(static tool => (tool.Name, tool.State)));
        Assert.Empty(listed.Servers);
        Assert.Equal((ErrorCodes.McpRegistrationInvalid.Value, ErrorCodes.McpRegistrationInvalid.Value, ErrorCodes.RoleNotPermitted.Value), (keyed.Code, misnamed.Code, notOwner.Code));
        Assert.Contains("stored key", keyed.Message, StringComparison.Ordinal);
        Assert.Empty(owner.EventsOf<McpChangedBody>(UiMethods.McpChanged));
        Assert.Empty((await bench.EventsAsync()).OfType<Ag1.Contracts.Events.McpServerRegistered>());
    }

    private async Task<HostBench> StartAsync()
    {
        _server.Respond(_mcp.Answer);
        var resolver = new ScriptedResolver();
        for (int answer = 0; answer < 64; answer++)
        {
            resolver.Answer("mcp.example.com", "93.184.215.14");
        }

        return await HostBench.StartAsync(offline: false, providers: new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, new FixtureConnector(_server), Vault: null, []));
    }
}
