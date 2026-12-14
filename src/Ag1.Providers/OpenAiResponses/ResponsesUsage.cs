using System.Text.Json;
using Ag1.Contracts.Model;

namespace Ag1.Providers.OpenAiResponses;

/// <summary>
/// The usage of one OpenAI Responses answer (native adapters of 2026-12-03; never live-verified), given once and whole when it ends.
/// Its input counts every token, those read from the cache and those written to it among them, which do not overlap; the writes for
/// twelve hours are a part of the writes; its output counts the reasoning. A member that is absent or null is 0; a figure that is
/// not a whole number, is negative, or is a part larger than its whole is malformed.
/// </summary>
internal static class ResponsesUsage
{
    /// <summary>The neutral usage of a <c>response.usage</c> object.</summary>
    /// <exception cref="FormatException">The figures are malformed.</exception>
    public static Usage Read(JsonElement usage)
    {
        Require(usage.ValueKind == JsonValueKind.Object, "usage that is not an object");
        JsonElement? inputDetails = Details(usage, "input_tokens_details");
        JsonElement? writeDetails = inputDetails is { } details ? Details(details, "cache_write_tokens_details") : null;
        JsonElement? outputDetails = Details(usage, "output_tokens_details");
        int input = Count(usage, "input_tokens");
        int output = Count(usage, "output_tokens");
        int cached = inputDetails is { } read ? Count(read, "cached_tokens") : 0;
        int write = inputDetails is { } written ? Count(written, "cache_write_tokens") : 0;
        int writeLong = writeDetails is { } lifetimes ? Count(lifetimes, "ttl_12h_tokens") : 0;
        int reasoning = outputDetails is { } produced ? Count(produced, "reasoning_tokens") : 0;
        Require((long)cached + write <= input && writeLong <= write && reasoning <= output, "a part of usage larger than its whole");
        return new Usage(input, output, cached, write, writeLong, reasoning);
    }

    private static JsonElement? Details(JsonElement element, string name) => element.TryGetProperty(name, out JsonElement value) switch
    {
        false => null,
        true when value.ValueKind == JsonValueKind.Null => null,
        true when value.ValueKind == JsonValueKind.Object => value,
        _ => throw new FormatException(name),
    };

    private static int Count(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return 0;
        }

        int count = value.GetInt32();
        Require(count >= 0, "a negative usage figure");
        return count;
    }

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new FormatException(problem);
        }
    }
}
