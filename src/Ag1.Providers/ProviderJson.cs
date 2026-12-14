using System.Text.Json;

namespace Ag1.Providers;

/// <summary>JSON checks the adapters share.</summary>
internal static class ProviderJson
{
    /// <summary>Whether <paramref name="json"/> is one JSON object.</summary>
    public static bool IsObject(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The <c>type</c> of an opaque block's JSON object, or null when it is not an object with a string <c>type</c> (native adapters of
    /// 2026-12-03). Each adapter replays only the opaque blocks of its own wire, told apart by this: an Anthropic block always has a
    /// type that is not <see cref="ResponsesReasoning"/>; an OpenAI Responses reasoning item has that type; a Gemini thought signature
    /// (<see cref="GeminiSignature"/>) has none.
    /// </summary>
    public static string? TypeOf(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("type", out JsonElement type)
                && type.ValueKind == JsonValueKind.String
                    ? type.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The type of an OpenAI Responses reasoning item, kept as an opaque block and replayed on that wire only.</summary>
    public const string ResponsesReasoning = "reasoning";

    /// <summary>The one member of a Gemini thought signature kept as an opaque block: <c>{"thoughtSignature":"..."}</c>, replayed on that wire only.</summary>
    public const string GeminiSignature = "thoughtSignature";

    /// <summary>Whether an opaque block is one the Anthropic wire sends back: an object with a type that is not another wire's.</summary>
    public static bool IsAnthropicBlock(string json) => TypeOf(json) is { } type && !string.Equals(type, ResponsesReasoning, StringComparison.Ordinal);
}
