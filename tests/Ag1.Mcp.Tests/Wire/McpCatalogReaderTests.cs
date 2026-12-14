using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>
/// AC-7.01's pagination (P7.4 contract 1; plan revision 104, design notes C3): pages gathered in order, at most 32
/// of them and 1,024 tools, a cursor or a name given twice refused, and each tool held to its shape.
/// </summary>
public sealed class McpCatalogReaderTests
{
    [Fact]
    public void Pages_are_gathered_in_order_until_no_cursor_is_given()
    {
        var catalog = new McpCatalogReader();

        Assert.Equal("p2", catalog.Read(Page("{\"tools\":[" + Tool("a") + "," + Tool("b", "\"reads b\"") + "],\"nextCursor\":\"p2\"}")));
        Assert.Null(catalog.Read(Page("{\"tools\":[" + Tool("c") + "],\"nextCursor\":null}")));

        Assert.Equal(["a", "b", "c"], catalog.Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        Assert.Equal((2, "reads b", (string?)null), (catalog.Pages, catalog.Tools[1].Description, catalog.Tools[0].Description));
        Assert.Equal(JsonValueKind.Object, catalog.Tools[2].InputSchema.ValueKind);
    }

    [Fact]
    public void An_empty_page_without_a_cursor_ends_an_empty_catalog()
    {
        var catalog = new McpCatalogReader();

        Assert.Null(catalog.Read(Page("{\"tools\":[]}")));
        Assert.Empty(catalog.Tools);
    }

    [Fact]
    public void Thirty_two_pages_are_taken_and_a_thirty_second_that_names_another_is_refused()
    {
        var full = new McpCatalogReader();
        for (int page = 1; page < McpLimits.MaxListPages; page++)
        {
            Assert.Equal("c" + page, full.Read(Page("{\"tools\":[],\"nextCursor\":\"c" + page + "\"}")));
        }

        Assert.Null(full.Read(Page("{\"tools\":[]}")));
        Assert.Equal(32, full.Pages);

        var over = new McpCatalogReader();
        for (int page = 1; page < McpLimits.MaxListPages; page++)
        {
            _ = over.Read(Page("{\"tools\":[],\"nextCursor\":\"c" + page + "\"}"));
        }

        Refused(() => over.Read(Page("{\"tools\":[],\"nextCursor\":\"c32\"}")), ErrorCodes.McpCatalogTooLarge);
    }

    [Fact]
    public void One_thousand_and_twenty_four_tools_are_taken_and_one_more_is_refused()
    {
        var full = new McpCatalogReader();
        Assert.Null(full.Read(Page("{\"tools\":[" + string.Join(',', Enumerable.Range(0, McpLimits.MaxTools).Select(static n => Tool("t" + n))) + "]}")));
        Assert.Equal(1024, full.Tools.Count);

        var over = new McpCatalogReader();
        _ = over.Read(Page("{\"tools\":[" + string.Join(',', Enumerable.Range(0, McpLimits.MaxTools).Select(static n => Tool("t" + n))) + "],\"nextCursor\":\"more\"}"));
        Refused(() => over.Read(Page("{\"tools\":[" + Tool("last") + "]}")), ErrorCodes.McpCatalogTooLarge);
    }

    [Fact]
    public void A_cursor_given_twice_is_a_loop()
    {
        var catalog = new McpCatalogReader();
        _ = catalog.Read(Page("{\"tools\":[],\"nextCursor\":\"same\"}"));

        Refused(() => catalog.Read(Page("{\"tools\":[],\"nextCursor\":\"same\"}")), ErrorCodes.McpMalformed);
    }

    [Fact]
    public void A_name_given_twice_on_one_page_or_across_pages_is_refused()
    {
        Refused(() => new McpCatalogReader().Read(Page("{\"tools\":[" + Tool("a") + "," + Tool("a") + "]}")), ErrorCodes.McpMalformed);

        var catalog = new McpCatalogReader();
        _ = catalog.Read(Page("{\"tools\":[" + Tool("a") + "],\"nextCursor\":\"2\"}"));
        Refused(() => catalog.Read(Page("{\"tools\":[" + Tool("a") + "]}")), ErrorCodes.McpMalformed);
    }

    [Fact]
    public void A_name_of_one_to_128_characters_is_taken()
    {
        var catalog = new McpCatalogReader();

        Assert.Null(catalog.Read(Page("{\"tools\":[" + Tool("x") + "," + Tool(new string('n', McpLimits.MaxToolNameLength)) + "]}")));
        Assert.Equal(2, catalog.Tools.Count);
    }

    [Theory]
    [InlineData("{\"inputSchema\":{}}")]
    [InlineData("{\"name\":\"\",\"inputSchema\":{}}")]
    [InlineData("{\"name\":7,\"inputSchema\":{}}")]
    [InlineData("{\"name\":\"t\"}")]
    [InlineData("{\"name\":\"t\",\"inputSchema\":[]}")]
    [InlineData("{\"name\":\"t\",\"inputSchema\":{},\"description\":1}")]
    [InlineData("\"t\"")]
    public void A_tool_of_another_shape_is_malformed(string tool) =>
        Refused(() => new McpCatalogReader().Read(Page("{\"tools\":[" + tool + "]}")), ErrorCodes.McpMalformed);

    [Fact]
    public void A_name_of_129_characters_is_malformed() =>
        Refused(() => new McpCatalogReader().Read(Page("{\"tools\":[" + Tool(new string('n', McpLimits.MaxToolNameLength + 1)) + "]}")), ErrorCodes.McpMalformed);

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"tools\":{}}")]
    [InlineData("[]")]
    [InlineData("{\"tools\":[],\"nextCursor\":3}")]
    public void A_page_of_another_shape_is_malformed(string page) =>
        Refused(() => new McpCatalogReader().Read(Page(page)), ErrorCodes.McpMalformed);

    private static string Tool(string name, string? description = null) =>
        "{\"name\":\"" + name + "\"" + (description is null ? string.Empty : ",\"description\":" + description) + ",\"inputSchema\":{\"type\":\"object\"}}";

    private static JsonElement Page(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static void Refused(Func<string?> read, ErrorCode code) =>
        Assert.Equal(code, Assert.Throws<McpException>(() => read()).Code);
}
