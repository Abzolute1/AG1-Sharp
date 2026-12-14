using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// Gathers one server's catalog from the pages of <c>tools/list</c> (P7.4 contract 1; plan revision 104,
/// design notes C3): at most 32 pages and 1,024 tools; a cursor given twice, or a tool name given twice, is
/// refused. A 32nd page that still names a next cursor is refused at once, so that no 33rd page is asked for.
/// </summary>
public sealed class McpCatalogReader
{
    private readonly List<McpToolDefinition> _tools = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly HashSet<string> _cursors = new(StringComparer.Ordinal);

    /// <summary>The pages read so far.</summary>
    public int Pages { get; private set; }

    /// <summary>The tools read so far, in the order the server listed them.</summary>
    public IReadOnlyList<McpToolDefinition> Tools => _tools;

    /// <summary>Reads one page's result and returns its next cursor, or null when the catalog is complete.</summary>
    /// <exception cref="McpException">The page breaks a rule of the catalog.</exception>
    public string? Read(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("tools", out JsonElement tools) || tools.ValueKind != JsonValueKind.Array)
        {
            throw Malformed("a tools/list result holds no tools array");
        }

        Pages++;
        foreach (JsonElement tool in tools.EnumerateArray())
        {
            if (_tools.Count == McpLimits.MaxTools)
            {
                throw new McpException(ErrorCodes.McpCatalogTooLarge, "The MCP server lists more than 1,024 tools.");
            }

            McpToolDefinition definition = Tool(tool);
            if (!_names.Add(definition.Name))
            {
                throw Malformed("a tool's name is given twice");
            }

            _tools.Add(definition);
        }

        string? next = Cursor(result);
        if (next is not null && Pages == McpLimits.MaxListPages)
        {
            throw new McpException(ErrorCodes.McpCatalogTooLarge, "The MCP server's catalog takes more than 32 pages.");
        }

        return next is not null && !_cursors.Add(next) ? throw Malformed("a cursor is given twice") : next;
    }

    private static McpToolDefinition Tool(JsonElement tool)
    {
        if (tool.ValueKind != JsonValueKind.Object
            || !tool.TryGetProperty("name", out JsonElement name) || name.ValueKind != JsonValueKind.String
            || name.GetString() is not { Length: >= 1 and <= McpLimits.MaxToolNameLength } text)
        {
            throw Malformed("a tool's name is not a string of 1 to 128 characters");
        }

        if (!tool.TryGetProperty("inputSchema", out JsonElement schema) || schema.ValueKind != JsonValueKind.Object)
        {
            throw Malformed("a tool's inputSchema is not an object");
        }

        string? description = null;
        if (tool.TryGetProperty("description", out JsonElement given))
        {
            description = given.ValueKind == JsonValueKind.String ? given.GetString() : throw Malformed("a tool's description is not a string");
        }

        return new McpToolDefinition(text, description, schema.Clone());
    }

    private static string? Cursor(JsonElement result)
    {
        if (!result.TryGetProperty("nextCursor", out JsonElement cursor) || cursor.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return cursor.ValueKind == JsonValueKind.String ? cursor.GetString() : throw Malformed("a nextCursor is not a string");
    }

    private static McpException Malformed(string why) => new(ErrorCodes.McpMalformed, "The MCP server's catalog is malformed: " + why + ".");
}
