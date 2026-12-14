using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ag1.LiveSmoke;

/// <summary>
/// What the gate reads from a Messages request body before it is sent, as <c>src/Ag1.Providers/Anthropic/AnthropicRequest.cs</c>
/// writes it: the model, <c>max_tokens</c>, <c>output_config.effort</c>, the thinking settings, whether a fallback is asked for, and
/// the shape of the history. For the prefix comparison each part is kept as a digest of its JSON with every <c>cache_control</c>
/// member taken out, the request's two breakpoint markers among them. No text of the conversation is kept.
/// </summary>
internal sealed record RequestFacts(
    string? Model,
    long? MaxTokens,
    string? Effort,
    string? Thinking,
    bool Fallbacks,
    bool Stream,
    int Bytes,
    int ToolCount,
    int ThinkingBlocksSent,
    IReadOnlyList<string> ToolCallsSent,
    string Head,
    IReadOnlyList<MessageDigest> Messages)
{
    /// <summary>The facts of <paramref name="body"/>.</summary>
    /// <exception cref="JsonException">The body is not a JSON object.</exception>
    public static RequestFacts Parse(ReadOnlyMemory<byte> body)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("The request body is not a JSON object.");
        }

        int thinking = 0;
        var calls = new List<string>();
        var messages = new List<MessageDigest>();
        if (root.TryGetProperty("messages", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement message in list.EnumerateArray())
            {
                messages.Add(Digest(message, ref thinking, calls));
            }
        }

        return new RequestFacts(
            Text(root, "model"),
            root.TryGetProperty("max_tokens", out JsonElement max) && max.TryGetInt64(out long limit) ? limit : null,
            root.TryGetProperty("output_config", out JsonElement output) && output.ValueKind == JsonValueKind.Object ? Text(output, "effort") : null,
            root.TryGetProperty("thinking", out JsonElement settings) ? Canonical(settings) : null,
            root.TryGetProperty("fallbacks", out _),
            root.TryGetProperty("stream", out JsonElement stream) && stream.ValueKind == JsonValueKind.True,
            body.Length,
            root.TryGetProperty("tools", out JsonElement tools) && tools.ValueKind == JsonValueKind.Array ? tools.GetArrayLength() : 0,
            thinking,
            [.. calls.Distinct(StringComparer.Ordinal)],
            HeadDigest(root),
            messages);
    }

    /// <summary>
    /// The JSON of <paramref name="element"/> as written again with every <c>cache_control</c> member left out, which is what one
    /// request must share byte for byte with the next.
    /// </summary>
    public static string Canonical(JsonElement element)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(writer, element);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string? Text(JsonElement element, string member) =>
        element.TryGetProperty(member, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Everything before the messages that a cached prefix depends on: model, tools, system, thinking and effort.</summary>
    private static string HeadDigest(JsonElement root)
    {
        string[] parts = ["model", "tools", "system", "thinking", "output_config"];
        string joined = string.Join('\n', parts.Select(part => part + "=" + (root.TryGetProperty(part, out JsonElement value) ? Canonical(value) : "-")));
        return Hash(joined);
    }

    private static MessageDigest Digest(JsonElement message, ref int thinking, List<string> calls)
    {
        string role = Text(message, "role") ?? "?";
        var blocks = new List<string>();
        if (message.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement block in content.EnumerateArray())
            {
                string type = Text(block, "type") ?? "?";
                if (string.Equals(role, "assistant", StringComparison.Ordinal) && type is "thinking" or "redacted_thinking")
                {
                    thinking++;
                }

                if (string.Equals(type, "tool_use", StringComparison.Ordinal) && Text(block, "name") is { } name)
                {
                    calls.Add(name);
                }

                blocks.Add(type + ":" + Hash(Canonical(block)));
            }
        }
        else if (message.TryGetProperty("content", out JsonElement single))
        {
            blocks.Add("text:" + Hash(Canonical(single)));
        }

        return new MessageDigest(role, blocks);
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, "cache_control", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
