using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.Kernel.Mcp;

/// <summary>
/// What the model is shown of a server's answer (audit 2026-12-02 T10, item 6). It is all the server's words, and the caller
/// envelopes it as the server's; nothing here is read as an instruction by the harness. Each content kind is handled on purpose:
/// <list type="bullet">
/// <item><c>text</c> is shown.</item>
/// <item><c>resource</c> with text is shown under its URI; with a blob it is named and not shown.</item>
/// <item><c>image</c> and <c>audio</c> are named with their type and size and not shown: the model is offered no media from a
/// server, and the response, kept whole as the call's artifact, holds them.</item>
/// <item><c>resource_link</c> is named and not fetched: AG1 Sharp reads no MCP resources.</item>
/// <item><c>structuredContent</c> is shown as compact JSON when no text was given, and otherwise named as kept in the artifact,
/// since a server that gives it also gives it as text.</item>
/// <item>Any other kind is named as not supported and not shown.</item>
/// </list>
/// A URI, a media type or a kind is named only in a plain shape, so that a server cannot write a line of its own through one.
/// </summary>
internal static class McpContent
{
    /// <summary>The most characters of a JSON-RPC error's message the model is shown (2 KiB).</summary>
    public const int MaxErrorMessage = 2048;

    private const int MaxUri = 512;

    /// <summary>The text of a call's result object.</summary>
    public static string Text(string result)
    {
        using JsonDocument document = JsonDocument.Parse(result);
        JsonElement root = document.RootElement;
        var text = new StringBuilder();
        bool shown = false;
        if (root.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in content.EnumerateArray())
            {
                shown |= Item(item, text);
            }
        }

        if (root.TryGetProperty("structuredContent", out JsonElement structured) && structured.ValueKind != JsonValueKind.Undefined)
        {
            text.Append(shown ? "[structured content, also given above as text; kept whole in the response artifact]\n" : Compact(structured) + "\n");
            shown = true;
        }

        return text.Length == 0 ? "(no content)\n" : text.ToString();
    }

    /// <summary>The words of a JSON-RPC error the server answered a call with: its code, and its message cut to 2 KiB.</summary>
    public static string Error(long code, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string cut = message.Length <= MaxErrorMessage ? message : string.Concat(message.AsSpan(0, MaxErrorMessage), " [cut at 2 KiB]");
        return string.Create(CultureInfo.InvariantCulture, $"The server answered with JSON-RPC error {code}: {cut}\n");
    }

    private static bool Item(JsonElement item, StringBuilder text)
    {
        string kind = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String ? type.GetString()! : string.Empty;
        switch (kind)
        {
            case "text" when String(item, "text") is { } words:
                text.Append(words).Append('\n');
                return true;
            case "image" or "audio":
                int size = String(item, "data")?.Length ?? 0;
                text.Append(CultureInfo.InvariantCulture, $"[{kind} content, {Plain(String(item, "mimeType"), 64) ?? "of an unnamed type"}, {size} characters of base64: kept whole in the response artifact, not shown]\n");
                return false;
            case "resource" when item.TryGetProperty("resource", out JsonElement resource) && resource.ValueKind == JsonValueKind.Object:
                string uri = Plain(String(resource, "uri"), MaxUri) ?? "an unnamed resource";
                if (String(resource, "text") is { } body)
                {
                    text.Append("[resource ").Append(uri).Append("]\n").Append(body).Append('\n');
                    return true;
                }

                text.Append("[resource ").Append(uri).Append(": binary, kept whole in the response artifact, not shown]\n");
                return false;
            case "resource_link":
                text.Append("[resource link ").Append(Plain(String(item, "uri"), MaxUri) ?? "of an unnamed resource").Append(": not fetched, since AG1 Sharp reads no MCP resources]\n");
                return false;
            default:
                text.Append('[').Append(Plain(kind, 32) ?? "unnamed").Append(" content: not supported, kept in the response artifact, not shown]\n");
                return false;
        }
    }

    private static string? String(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The value when it is short and plain (no space, no control, no bracket, ASCII); otherwise null.</summary>
    private static string? Plain(string? value, int max) =>
        value is { Length: > 0 } && value.Length <= max && value.All(static c => c is > ' ' and < '\x7f' and not '[' and not ']') ? value : null;

    private static string Compact(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
