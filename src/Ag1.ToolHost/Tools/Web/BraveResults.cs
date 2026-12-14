using System.Text.Json;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Reads an answer of Brave Search's web API (2026-12-03, the keyed search the user may add): <c>web.results[]</c> with its title,
/// URL, description (or its first extra snippet) and the page's age when Brave knows it. Its HTML emphasis is dropped.
/// </summary>
internal static class BraveResults
{
    /// <summary>The results; null when the answer is not Brave's JSON.</summary>
    public static List<WebResult>? Read(byte[] body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
            if (!document.RootElement.TryGetProperty("web", out JsonElement web) || !web.TryGetProperty("results", out JsonElement results) || results.ValueKind != JsonValueKind.Array)
            {
                return document.RootElement.ValueKind == JsonValueKind.Object ? [] : null;
            }

            var found = new List<WebResult>();
            foreach (JsonElement result in results.EnumerateArray().Take(BingFeed.MaxItems))
            {
                string? address = DuckDuckGoPage.Unwrap(Text(result, "url"));
                string title = DuckDuckGoPage.Cut(Plain(Text(result, "title")));
                string snippet = Text(result, "description") is { Length: > 0 } description ? description
                    : result.TryGetProperty("extra_snippets", out JsonElement extra) && extra.ValueKind == JsonValueKind.Array && extra.GetArrayLength() > 0 && extra[0].ValueKind == JsonValueKind.String ? extra[0].GetString()! : string.Empty;
                if (address is not null && title.Length > 0)
                {
                    found.Add(new WebResult(title, address, DuckDuckGoPage.Cut(Plain(snippet)), BingFeed.Day(Text(result, "page_age"))));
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

    /// <summary>Brave's text with its <c>&lt;strong&gt;</c> marks and entities read as text.</summary>
    private static string Plain(string? text) =>
        text is null ? string.Empty : string.Concat(HtmlTokenizer.Tokenize(text).Where(static token => token.Kind == HtmlTokenKind.Text).Select(static token => token.Text));
}
