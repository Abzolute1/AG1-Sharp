using System.Globalization;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// What a page says about itself beyond its title (2026-12-03): the site's own name (<c>og:site_name</c>, <c>application-name</c>)
/// and the day it was published, from its metadata (<c>article:published_time</c> and its kin), from structured data
/// (<c>"datePublished"</c>), or from the first <c>&lt;time datetime&gt;</c>, in that order. A modified date stands in only when no
/// published one is given. A value that is not a date is no date.
/// </summary>
internal static class PageFacts
{
    private static readonly string[] PublishedNames = ["article:published_time", "og:published_time", "datepublished", "date", "dc.date", "dc.date.issued", "pubdate", "publish-date", "sailthru.date", "parsely-pub-date"];
    private static readonly string[] ModifiedNames = ["article:modified_time", "og:updated_time", "datemodified", "last-modified"];

    /// <summary>The site's own name, or null.</summary>
    public static string? Site(IEnumerable<PageReader.Node> nodes)
    {
        foreach (PageReader.Node meta in nodes.Where(static node => node.Name is "meta"))
        {
            if ((meta.Attribute("property") ?? meta.Attribute("name"))?.ToLowerInvariant() is "og:site_name" or "application-name"
                && meta.Attribute("content") is { Length: > 0 and <= 200 } name)
            {
                return name.Trim();
            }
        }

        return null;
    }

    /// <summary>The day the page was published, as <c>yyyy-MM-dd</c>, or null.</summary>
    public static string? Published(IEnumerable<PageReader.Node> nodes, string html)
    {
        List<PageReader.Node> all = [.. nodes];
        return Meta(all, PublishedNames) ?? Structured(html, "\"datePublished\"") ?? Meta(all, ModifiedNames) ?? Structured(html, "\"dateModified\"")
            ?? all.Where(static node => node.Name is "time").Select(static node => Day(node.Attribute("datetime"))).FirstOrDefault(static day => day is not null);
    }

    /// <summary>A date and time as the day it falls on, <c>yyyy-MM-dd</c>; null for anything that is not one or not plausible.</summary>
    internal static string? Day(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 64)
        {
            return null;
        }

        return DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset when) && when.Year is >= 1990 and <= 2100
            ? when.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
    }

    private static string? Meta(List<PageReader.Node> nodes, string[] names)
    {
        foreach (string name in names)
        {
            foreach (PageReader.Node node in nodes)
            {
                string? key = (node.Attribute("property") ?? node.Attribute("name") ?? node.Attribute("itemprop"))?.ToLowerInvariant();
                if (string.Equals(key, name, StringComparison.Ordinal) && Day(node.Attribute("content") ?? node.Attribute("datetime")) is { } day)
                {
                    return day;
                }
            }
        }

        return null;
    }

    /// <summary>The first value of <paramref name="key"/> in the page's structured data, such as <c>"datePublished":"2026-11-29T08:01:00Z"</c>.</summary>
    private static string? Structured(string html, string key)
    {
        int at = html.IndexOf(key, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        int open = html.IndexOf('"', at + key.Length);
        int close = open < 0 ? -1 : html.IndexOf('"', open + 1);
        return open < 0 || close < 0 || close - open > 64 || html.AsSpan(at + key.Length, open - at - key.Length).Trim().ToString() is not ":" ? null : Day(html[(open + 1)..close]);
    }
}
