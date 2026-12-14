using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// The catalog's side of <c>mcp_search</c> and <c>mcp_call</c> (plan revision 112, design notes C11): a server's name
/// by its rule and a call's arguments as one JSON object are checked before anything runs; the question shows the call's own words.
/// </summary>
public sealed class McpSpecTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    [Theory]
    [InlineData("mcp_search", "{\"server\":\"Fixture\"}", "$/server")]
    [InlineData("mcp_call", "{\"server\":\"fix ture\",\"tool\":\"echo\"}", "$/server")]
    [InlineData("mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"[1]\"}", "$/arguments")]
    [InlineData("mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"not json\"}", "$/arguments")]
    [InlineData("mcp_call", "{\"server\":\"fixture\"}", "tool")]
    public void A_call_the_mcp_tools_cannot_make_is_refused_before_it_runs(string tool, string arguments, string problem)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.False(Catalog.TryPrepare(tool, given.RootElement, out _, out ToolFailure? failure));

        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mcp_search", "{}")]
    [InlineData("mcp_search", "{\"server\":\"fixture\",\"query\":\"echo\"}")]
    [InlineData("mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\"}")]
    [InlineData("mcp_call", "{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"{\\\"text\\\":\\\"hi\\\"}\"}")]
    public void A_well_formed_call_is_prepared(string tool, string arguments)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.True(Catalog.TryPrepare(tool, given.RootElement, out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);

        Assert.Empty(call.RuleArguments);
    }

    [Fact]
    public void A_calls_question_shows_the_server_the_tool_and_the_arguments_as_given()
    {
        using JsonDocument given = JsonDocument.Parse("{\"server\":\"fixture\",\"tool\":\"echo\",\"arguments\":\"{\\\"text\\\": \\\"hi\\\"}\"}");
        Assert.True(Catalog.TryPrepare("mcp_call", given.RootElement, out PreparedToolCall? call, out _));

        Assert.Equal(
            [("Server", "fixture"), ("Tool", "echo"), ("Arguments", "{\"text\": \"hi\"}")],
            Catalog.Describe(call, new Ag1.Domain.Tools.ToolHostEnvironment([Ag1.Domain.Containment.ContainmentTier.ReadOnly], []), preview: null).Select(static field => (field.Label, field.Value)));
    }
}
