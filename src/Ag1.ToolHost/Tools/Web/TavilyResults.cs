using System.Text.Json;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Tavily's search API (2026-12-13, the second keyed search the user may add, as docs.tavily.com describes it): the request's JSON body,
/// and its answer's <c>results[]</c> read as title, URL, content as the snippet and the published date when Tavily gives one. The key
/// is not in the body: the Host adds it as <c>Authorization: Bearer</c> at the send.
/// </summary>
internal static class TavilyResults
{
    /// <summary>The most results asked for, Tavily's own limit.</summary>
    public const int MaxResults = 20;

    /// <summary>The request: the query, a basic search of up to <see cref="MaxResults"/>, Tavily's news topic for something recent, and the recency as its time range.</summary>
    public static byte[] Request(string query, bool news, string? recency)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("query", query);
            writer.WriteString("search_depth", "basic");
            writer.WriteNumber("max_results", MaxResults);
            writer.WriteString("topic", news ? "news" : "general");
            if (recency is { Length: > 0 })
            {
                writer.WriteString("time_range", recency);
            }

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>The results; null when the answer is not Tavily's JSON.</summary>
    public static List<WebResult>? Read(byte[] body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
            if (!document.RootElement.TryGetProperty("results", out JsonElement results) || results.ValueKind != JsonValueKind.Array)
            {
                return document.RootElement.ValueKind == JsonValueKind.Object ? [] : null;
            }

            var found = new List<WebResult>();
            foreach (JsonElement result in results.EnumerateArray().Take(BingFeed.MaxItems))
            {
                string? address = DuckDuckGoPage.Unwrap(Text(result, "url"));
                string title = DuckDuckGoPage.Cut(Text(result, "title") ?? string.Empty);
                if (address is not null && title.Length > 0)
                {
                    found.Add(new WebResult(title, address, DuckDuckGoPage.Cut(Text(result, "content") ?? string.Empty), BingFeed.Day(Text(result, "published_date"))));
                }
            }

            return found;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
