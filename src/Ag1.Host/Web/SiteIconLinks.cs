using System.Text.RegularExpressions;

namespace Ag1.Host.Web;

/// <summary>
/// The icons a site's home page names in its head (2026-12-03): <c>&lt;link rel="icon"&gt;</c>, <c>shortcut icon</c> and
/// <c>apple-touch-icon</c>, made absolute against the page (or its <c>&lt;base&gt;</c>), https only, SVG left out (it is not decoded
/// here), the smallest declared size that is at least 32 pixels first. At most <see cref="MaxLinks"/> are tried.
/// </summary>
internal static partial class SiteIconLinks
{
    /// <summary>The most bytes of a home page read for its links.</summary>
    public const int MaxPageBytes = 256 * 1024;

    /// <summary>The most links tried.</summary>
    public const int MaxLinks = 4;

    /// <summary>The icons the page names, best first.</summary>
    public static IReadOnlyList<Uri> Read(string html, Uri page)
    {
        int end = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        string head = end > 0 ? html[..end] : html[..Math.Min(html.Length, 64 * 1024)];
        Uri root = Base().Match(head) is { Success: true } based && Value(based.Value, "href") is { } baseHref && Uri.TryCreate(page, baseHref, out Uri? declared) ? declared : page;
        var found = new List<(Uri Link, int Rank)>();
        foreach (Match link in Link().Matches(head))
        {
            string rel = Value(link.Value, "rel")?.ToLowerInvariant() ?? string.Empty;
            string? href = Value(link.Value, "href");
            string type = Value(link.Value, "type")?.ToLowerInvariant() ?? string.Empty;
            bool icon = rel.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(static word => word is "icon" or "apple-touch-icon" or "apple-touch-icon-precomposed");
            if (!icon || href is null || type.Contains("svg", StringComparison.Ordinal) || href.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                || !Uri.TryCreate(root, href.Trim(), out Uri? absolute) || !string.Equals(absolute.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            {
                continue;
            }

            found.Add((absolute, Rank(Value(link.Value, "sizes"))));
        }

        return [.. found.OrderBy(static link => link.Rank).Select(static link => link.Link).DistinctBy(static link => link.AbsoluteUri, StringComparer.Ordinal).Take(MaxLinks)];
    }

    /// <summary>How good a declared size is: 32 to 64 pixels best, larger next, unknown then, smaller last.</summary>
    private static int Rank(string? sizes)
    {
        string first = (sizes ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return int.TryParse(first.Split('x', 'X')[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int side)
            ? side switch { >= 32 and <= 64 => side, > 64 and <= 256 => 1000 + side, _ => 3000 + side }
            : 2000;
    }

    private static string? Value(string tag, string name)
    {
        Match match = Attribute().Matches(tag).FirstOrDefault(found => string.Equals(found.Groups["name"].Value, name, StringComparison.OrdinalIgnoreCase)) ?? Match.Empty;
        return match.Success ? System.Net.WebUtility.HtmlDecode(match.Groups["value"].Value) : null;
    }

    [GeneratedRegex("<link\\b[^>]{0,2000}>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Link();

    [GeneratedRegex("<base\\b[^>]{0,2000}>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Base();

    [GeneratedRegex("(?<name>[a-zA-Z-]+)\\s*=\\s*(?:\"(?<value>[^\"]*)\"|'(?<value>[^']*)'|(?<value>[^\\s>\"']+))", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Attribute();
}
