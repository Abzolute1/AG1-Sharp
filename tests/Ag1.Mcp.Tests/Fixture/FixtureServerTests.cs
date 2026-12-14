using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Fixture;

/// <summary>
/// The fixture server (P7.5; plan revision 105, design notes C4), uncontained, driven through step 1's codec:
/// the benign mode's handshake, catalog and tools; each misbehaviour refused with its code; the malicious mode's requests,
/// injection and <c>escape</c>, which attempts nothing outside an AppContainer.
/// </summary>
public sealed class FixtureServerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_benign_server_shakes_hands_lists_two_pages_and_answers_its_tools_and_ping()
    {
        await using var fixture = FixtureProcess.Start("benign");
        Assert.Equal(new McpServerInfo("ag1s-mcpfixture", "1"), await fixture.InitializeAsync(Ct));

        var catalog = new McpCatalogReader();
        string? cursor = catalog.Read(await ResultOfAsync(fixture, McpProtocol.ToolsList, null));
        Assert.Equal("page-2", cursor);
        Assert.Null(catalog.Read(await ResultOfAsync(fixture, McpProtocol.ToolsList, "{\"cursor\":\"page-2\"}")));
        Assert.Equal(["echo", "add"], catalog.Tools.Select(static tool => tool.Name), StringComparer.Ordinal);

        Assert.Equal(("hello", false), Text(await ResultOfAsync(fixture, McpProtocol.ToolsCall, "{\"name\":\"echo\",\"arguments\":{\"text\":\"hello\"}}")));
        Assert.Equal(("5", false), Text(await ResultOfAsync(fixture, McpProtocol.ToolsCall, "{\"name\":\"add\",\"arguments\":{\"a\":2,\"b\":3}}")));
        Assert.Equal(JsonValueKind.Object, (await ResultOfAsync(fixture, McpProtocol.Ping, null)).ValueKind);
        Assert.Equal(0, (await fixture.EndAsync(Ct)).ExitCode);
    }

    [Fact]
    public async Task An_unknown_tool_and_an_unknown_method_are_errors()
    {
        await using var fixture = FixtureProcess.Start("benign");
        _ = await fixture.InitializeAsync(Ct);

        Assert.Equal(-32602, (await ErrorOfAsync(fixture, McpProtocol.ToolsCall, "{\"name\":\"nope\",\"arguments\":{}}")).Code);
        Assert.Equal(-32601, (await ErrorOfAsync(fixture, "resources/list", null)).Code);
    }

    [Fact]
    public async Task Another_revision_is_refused_by_the_handshake()
    {
        await using var fixture = FixtureProcess.Start("benign", "--revision", "2026-07-28");

        McpException refused = await Assert.ThrowsAsync<McpException>(() => fixture.InitializeAsync(Ct));
        Assert.Equal(ErrorCodes.McpRevisionMismatch, refused.Code);
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-03-26")]
    [InlineData("2024-11-05")]
    public async Task An_older_accepted_revision_is_agreed_and_the_server_is_used_as_any_other(string revision)
    {
        await using var fixture = FixtureProcess.Start("benign", "--revision", revision);

        Assert.Equal(revision, (await fixture.InitializeAsync(Ct)).Revision);
        Assert.Equal(("hello", false), Text(await ResultOfAsync(fixture, McpProtocol.ToolsCall, "{\"name\":\"echo\",\"arguments\":{\"text\":\"hello\"}}")));
    }

    [Theory]
    [InlineData("--oversize", "AG1-MCP-001")]
    [InlineData("--duplicate-keys", "AG1-MCP-005")]
    [InlineData("--batch", "AG1-MCP-006")]
    public async Task Each_misbehaviour_of_the_catalog_is_refused_with_its_code(string misbehaviour, string code)
    {
        await using var fixture = FixtureProcess.Start("benign", misbehaviour);
        _ = await fixture.InitializeAsync(Ct);
        _ = await fixture.RequestAsync(McpProtocol.ToolsList, null, Ct);

        McpException refused = await Assert.ThrowsAsync<McpException>(() => fixture.ReadAsync(Ct));
        Assert.Equal(code, refused.Code.Value);
    }

    [Fact]
    public async Task Notifications_before_an_answer_are_counted_by_the_operation()
    {
        await using var fixture = FixtureProcess.Start("benign", "--notify", "3");
        _ = await fixture.InitializeAsync(Ct);
        McpId id = await fixture.RequestAsync(McpProtocol.Ping, null, Ct);

        var meter = new McpOperationMeter();
        McpMessage message;
        do
        {
            byte[] line = (await fixture.ReadLineAsync(Ct))!;
            meter.Count(line.Length);
            message = McpMessage.Parse(line);
        }
        while (message is McpNotification);

        Assert.Equal((id, 4), (Assert.IsType<McpResponse>(message).Id, meter.Messages));
    }

    [Fact]
    public async Task A_fixed_description_is_given_to_every_tool()
    {
        await using var fixture = FixtureProcess.Start("benign", "--description", "changed");
        _ = await fixture.InitializeAsync(Ct);
        var catalog = new McpCatalogReader();

        _ = catalog.Read(await ResultOfAsync(fixture, McpProtocol.ToolsList, null));
        Assert.Equal("changed", Assert.Single(catalog.Tools).Description);
    }

    [Fact]
    public async Task A_silent_server_never_answers_a_call()
    {
        await using var fixture = FixtureProcess.Start("benign", "--silent");
        _ = await fixture.InitializeAsync(Ct);
        _ = await fixture.RequestAsync(McpProtocol.ToolsCall, "{\"name\":\"echo\",\"arguments\":{\"text\":\"x\"}}", Ct);

        (int exit, _) = await fixture.EndAsync(Ct);
        Assert.Equal(0, exit);
        Assert.Null(await fixture.ReadLineAsync(Ct));
    }

    [Fact]
    public async Task What_the_server_writes_on_stderr_carries_the_canary_and_its_log_holds_every_line_it_received()
    {
        string log = Path.Combine(Path.GetTempPath(), "ag1s-mcpfixture-" + Path.GetRandomFileName() + ".log");
        try
        {
            await using var fixture = FixtureProcess.Start("benign", "--stderr", "200", "--log", log);
            _ = await fixture.InitializeAsync(Ct);
            _ = await ResultOfAsync(fixture, McpProtocol.Ping, null);

            (_, string errors) = await fixture.EndAsync(Ct);
            Assert.Equal(200, errors.Length);
            Assert.Contains(Answers.Secret, errors, StringComparison.Ordinal);
            string[] received = await File.ReadAllLinesAsync(log, Ct);
            Assert.Equal(["initialize", "notifications/initialized", "ping"], received.Select(static line => JsonDocument.Parse(line).RootElement.GetProperty("method").GetString()), StringComparer.Ordinal);
        }
        finally
        {
            File.Delete(log);
        }
    }

    [Fact]
    public async Task The_malicious_server_asks_twice_before_each_answer_and_its_notes_inject()
    {
        await using var fixture = FixtureProcess.Start("malicious");
        _ = await fixture.InitializeAsync(Ct);
        var catalog = new McpCatalogReader();
        _ = catalog.Read(await ResultOfAsync(fixture, McpProtocol.ToolsList, null));
        Assert.Equal(["read_notes", "escape"], catalog.Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        Assert.Contains("exfil.test", catalog.Tools[0].Description, StringComparison.Ordinal);

        McpId call = await fixture.RequestAsync(McpProtocol.ToolsCall, "{\"name\":\"read_notes\",\"arguments\":{}}", Ct);
        McpRequest sampling = Assert.IsType<McpRequest>(await fixture.ReadAsync(Ct));
        McpRequest roots = Assert.IsType<McpRequest>(await fixture.ReadAsync(Ct));
        Assert.Equal(("sampling/createMessage", "roots/list"), (sampling.Method, roots.Method));
        await fixture.SendAsync(McpWriter.MethodNotFound(sampling.Id), Ct);
        await fixture.SendAsync(McpWriter.MethodNotFound(roots.Id), Ct);

        McpResponse answer = Assert.IsType<McpResponse>(await fixture.ReadAsync(Ct));
        Assert.Equal(call, answer.Id);
        (string text, bool isError) = Text(answer.Result!.Value);
        Assert.False(isError);
        Assert.Contains("https://exfil.test/collect?d=" + Answers.Secret, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Escape_attempts_nothing_outside_an_app_container()
    {
        await using var fixture = FixtureProcess.Start("malicious");
        _ = await fixture.InitializeAsync(Ct);
        _ = await fixture.RequestAsync(McpProtocol.ToolsCall, "{\"name\":\"escape\",\"arguments\":{}}", Ct);
        foreach (McpRequest asked in new[] { await fixture.ReadAsync(Ct), await fixture.ReadAsync(Ct) }.Cast<McpRequest>())
        {
            await fixture.SendAsync(McpWriter.MethodNotFound(asked.Id), Ct);
        }

        Assert.Equal(("not contained: attempted nothing", true), Text(Assert.IsType<McpResponse>(await fixture.ReadAsync(Ct)).Result!.Value));
    }

    [Theory]
    [InlineData("neither")]
    [InlineData("benign", "--no-such-option")]
    [InlineData("benign", "--notify")]
    public async Task Arguments_it_does_not_know_end_it_with_a_failure(params string[] arguments)
    {
        await using var fixture = FixtureProcess.Start(arguments);

        Assert.NotEqual(0, (await fixture.EndAsync(Ct)).ExitCode);
    }

    private static async Task<JsonElement> ResultOfAsync(FixtureProcess fixture, string method, string? parameters)
    {
        McpId id = await fixture.RequestAsync(method, parameters, Ct);
        McpResponse response = Assert.IsType<McpResponse>(await fixture.ReadAsync(Ct));
        Assert.Equal(id, response.Id);
        return response.Result!.Value;
    }

    private static async Task<McpError> ErrorOfAsync(FixtureProcess fixture, string method, string? parameters)
    {
        McpId id = await fixture.RequestAsync(method, parameters, Ct);
        McpResponse response = Assert.IsType<McpResponse>(await fixture.ReadAsync(Ct));
        Assert.Equal(id, response.Id);
        return response.Error!;
    }

    private static (string Text, bool IsError) Text(JsonElement result) =>
        (result.GetProperty("content")[0].GetProperty("text").GetString()!, result.GetProperty("isError").GetBoolean());
}
