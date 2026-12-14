using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// A JSON-RPC request id: a string, or an integer that fits in 64 bits (plan revision 104, design notes C3).
/// <c>null</c>, a fraction or another type is refused.
/// </summary>
public readonly record struct McpId
{
    private McpId(string? text, long number)
    {
        Text = text;
        Number = number;
    }

    /// <summary>The id when it is a string; null when it is a number.</summary>
    public string? Text { get; }

    /// <summary>The id when it is a number; 0 when it is a string.</summary>
    public long Number { get; }

    /// <summary>A numeric id.</summary>
    public static McpId Of(long number) => new(null, number);

    /// <summary>A string id.</summary>
    public static McpId Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new McpId(text, 0);
    }

    /// <summary>Reads an id from a message's <c>id</c> member.</summary>
    /// <exception cref="McpException">The id is neither a string nor a 64-bit integer.</exception>
    public static McpId Read(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.String => Of(id.GetString()!),
        JsonValueKind.Number when id.TryGetInt64(out long number) => Of(number),
        _ => throw new McpException(ErrorCodes.McpMalformed, "An MCP message's id is neither a string nor a 64-bit integer."),
    };

    /// <summary>Writes the id as the value of the writer's current member.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (Text is { } text)
        {
            writer.WriteStringValue(text);
        }
        else
        {
            writer.WriteNumberValue(Number);
        }
    }

    /// <inheritdoc/>
    public override string ToString() => Text is { } text ? "\"" + text + "\"" : Number.ToString(CultureInfo.InvariantCulture);
}
