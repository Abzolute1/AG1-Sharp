using System.Text;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Reads a results page of DuckDuckGo's HTML or lite endpoint (plan revision 76, design notes C21):
/// links of class <c>result__a</c> or <c>result-link</c> with the snippet that follows each, in the page's order, their
/// redirect links unwrapped, deduplicated by URL. Non-web links, links with a user name and DuckDuckGo's own are left out.
/// </summary>
internal static class DuckDuckGoPage
{
    /// <summary>The most characters of a title or a snippet kept.</summary>
    public const int MaxTextChars = 1_024;

    /// <summary>The most characters of a URL kept; a longer one is left out.</summary>
    public const int MaxUrlChars = 2_048;

    private static readonly string[] TrackingParameters = ["fbclid", "gclid", "mc_cid", "mc_eid", "msclkid"];

    public static (SearchPageKind Kind, List<WebResult> Results) Read(string html)
    {
        List<HtmlToken> tokens = HtmlTokenizer.Tokenize(html);
        if (tokens.Exists(IsChallenge))
        {
            return (SearchPageKind.Blocked, []);
        }

        var results = new List<WebResult>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool linked = false;
        for (int index = 0; index < tokens.Count; index++)
        {
            HtmlToken token = tokens[index];
            if (token.Kind != HtmlTokenKind.Start || !string.Equals(token.Name, "a", StringComparison.Ordinal) || !(token.HasClass("result__a") || token.HasClass("result-link")))
            {
                continue;
            }

            linked = true;
            (string title, int after) = TextOfElement(tokens, index);
            string snippet = SnippetAfter(tokens, after);
            if (Unwrap(token.Attribute("href")) is { } address && seen.Add(Canonical(address)) && Cut(title) is { Length: > 0 } shown)
            {
                results.Add(new WebResult(shown, address, Cut(snippet)));
            }
        }

        if (results.Count > 0)
        {
            return (SearchPageKind.Results, results);
        }

        return !linked && tokens.Exists(IsNoResults) ? (SearchPageKind.Empty, []) : (SearchPageKind.Unreadable, []);
    }

    /// <summary>The page a result link leads to: DuckDuckGo's redirect unwrapped; null for a link that is not to a web page elsewhere.</summary>
    internal static string? Unwrap(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        string link = href.Trim();
        if (link.StartsWith("//", StringComparison.Ordinal))
        {
            link = "https:" + link;
        }
        else if (link.StartsWith('/'))
        {
            link = "https://duckduckgo.com" + link;
        }

        if (!Uri.TryCreate(link, UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        if (IsDuckDuckGo(uri.Host) && uri.AbsolutePath.StartsWith("/l/", StringComparison.Ordinal) && Parameter(uri.Query, "uddg") is { } target)
        {
            return Uri.TryCreate(target, UriKind.Absolute, out Uri? unwrapped) ? Accept(unwrapped) : null;
        }

        return Accept(uri);
    }

    /// <summary>A URL as it is compared for duplicates: without its fragment, its tracking parameters and a trailing slash.</summary>
    internal static string Canonical(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri))
        {
            return address;
        }

        string[] kept = [.. uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(static pair => !IsTracking(pair))];
        string path = uri.AbsolutePath.Length > 1 ? uri.AbsolutePath.TrimEnd('/') : string.Empty;
        return $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}{(uri.IsDefaultPort ? string.Empty : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture))}{path}{(kept.Length == 0 ? string.Empty : "?" + string.Join('&', kept))}";
    }

    private static string? Accept(Uri uri) =>
        uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && !IsDuckDuckGo(uri.Host) && uri.OriginalString.Length <= MaxUrlChars
            ? uri.GetComponents(UriComponents.AbsoluteUri, UriFormat.UriEscaped)
            : null;

    private static bool IsDuckDuckGo(string host) =>
        host.Equals("duckduckgo.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".duckduckgo.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsTracking(string pair)
    {
        string name = pair.Split('=', 2)[0];
        return name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) || TrackingParameters.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static string? Parameter(string query, string name)
    {
        foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);
            if (parts.Length == 2 && string.Equals(parts[0], name, StringComparison.Ordinal))
            {
                return Uri.UnescapeDataString(parts[1].Replace('+', ' '));
            }
        }

        return null;
    }

    private static bool IsChallenge(HtmlToken token) =>
        token.Kind == HtmlTokenKind.Start
        && (string.Equals(token.Attribute("id"), "challenge-form", StringComparison.Ordinal)
            || (token.Attribute("class") is { } classes && classes.Contains("anomaly-modal", StringComparison.Ordinal))
            || (string.Equals(token.Name, "form", StringComparison.Ordinal) && token.Attribute("action") is { } action && action.Contains("anomaly", StringComparison.OrdinalIgnoreCase)));

    private static bool IsNoResults(HtmlToken token) =>
        (token.Kind == HtmlTokenKind.Start && token.HasClass("no-results"))
        || (token.Kind == HtmlTokenKind.Text && (token.Text.Contains("No results.", StringComparison.Ordinal) || token.Text.Contains("No more results", StringComparison.Ordinal)));

    /// <summary>The text inside the element that starts at <paramref name="start"/>, and the index after its end.</summary>
    private static (string Text, int After) TextOfElement(List<HtmlToken> tokens, int start)
    {
        string name = tokens[start].Name;
        var text = new StringBuilder();
        int depth = 1;
        int index = start + 1;
        bool script = false;
        for (; index < tokens.Count && depth > 0; index++)
        {
            HtmlToken token = tokens[index];
            if (token.Kind == HtmlTokenKind.Text)
            {
                text.Append(script ? string.Empty : token.Text);
            }
            else if (token.Name is "script" or "style")
            {
                script = token.Kind == HtmlTokenKind.Start;
            }
            else if (string.Equals(token.Name, name, StringComparison.Ordinal))
            {
                depth += token.Kind == HtmlTokenKind.Start ? 1 : -1;
            }
        }

        return (text.ToString(), index);
    }

    /// <summary>The snippet of the result whose link ended at <paramref name="from"/>: the next element of a snippet class before the next result.</summary>
    private static string SnippetAfter(List<HtmlToken> tokens, int from)
    {
        for (int index = from; index < tokens.Count; index++)
        {
            HtmlToken token = tokens[index];
            if (token.Kind != HtmlTokenKind.Start)
            {
                continue;
            }

            if (token.HasClass("result__a") || token.HasClass("result-link"))
            {
                return string.Empty;
            }

            if (token.HasClass("result__snippet") || token.HasClass("result-snippet"))
            {
                return TextOfElement(tokens, index).Text;
            }
        }

        return string.Empty;
    }

    internal static string Cut(string text)
    {
        string line = string.Join(' ', text.Split((char[])[' ', '\t', '\n', '\r', '\f', ' '], StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxTextChars ? line : line[..MaxTextChars];
    }
}
