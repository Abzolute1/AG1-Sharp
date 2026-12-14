using System.Globalization;
using System.Xml;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Reads Bing's RSS feeds of web and news results (2026-12-03), the keyless search used when DuckDuckGo refuses, fails or finds
/// nothing, and the source of dated news: each <c>item</c>'s title, link, description, date and, for news, its publisher. A news
/// link is Bing's click-through, whose <c>url</c> parameter is the article; it is unwrapped. No DTD is read and nothing is resolved.
/// </summary>
internal static class BingFeed
{
    /// <summary>The most items read from one feed.</summary>
    public const int MaxItems = 30;

    /// <summary>Whether it was a feed (false for anything else, such as a page asking for a human check) and its results.</summary>
    public static (bool Feed, List<WebResult> Results) Read(string xml)
    {
        var results = new List<WebResult>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true, MaxCharactersInDocument = 2_000_000 };
        bool feed = false;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            while (reader.Read() && results.Count < MaxItems)
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (reader.LocalName is "rss")
                {
                    feed = true;
                }
                else if (feed && reader.LocalName is "item" && Item(reader.ReadSubtree()) is { } item && seen.Add(DuckDuckGoPage.Canonical(item.Address)))
                {
                    results.Add(item);
                }
            }
        }
        catch (XmlException)
        {
            // A feed cut short or not a feed: what was read stands.
        }

        return (feed, results);
    }

    /// <summary>When an RSS date was, as <c>yyyy-MM-dd</c>; null when it cannot be read.</summary>
    internal static string? Day(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset when)
            ? when.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    private static WebResult? Item(XmlReader item)
    {
        using (item)
        {
            string title = string.Empty, link = string.Empty, description = string.Empty;
            string? date = null, publisher = null;
            item.Read();
            item.Read();
            while (!item.EOF)
            {
                if (item.NodeType != XmlNodeType.Element || item.LocalName is not ("title" or "link" or "description" or "pubDate" or "Source"))
                {
                    item.Read();
                    continue;
                }

                // Reading an element's content moves past its end, to the next node.
                switch (item.LocalName)
                {
                    case "title":
                        title = item.ReadElementContentAsString();
                        break;
                    case "link":
                        link = item.ReadElementContentAsString();
                        break;
                    case "description":
                        description = item.ReadElementContentAsString();
                        break;
                    case "pubDate":
                        date = Day(item.ReadElementContentAsString());
                        break;
                    case "Source":
                        publisher = item.ReadElementContentAsString();
                        break;
                }
            }

            string? address = DuckDuckGoPage.Unwrap(Unwrap(link.Trim()));
            string shown = DuckDuckGoPage.Cut(title);
            return address is null || shown.Length == 0 || IsBing(address) ? null : new WebResult(shown, address, DuckDuckGoPage.Cut(description), date, publisher is null ? null : DuckDuckGoPage.Cut(publisher));
        }
    }

    /// <summary>A news item's click-through link unwrapped to the article it names; any other link as it is.</summary>
    private static string Unwrap(string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) && IsBing(link) && uri.AbsolutePath.EndsWith("/apiclick.aspx", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = pair.Split('=', 2);
                if (parts.Length == 2 && parts[0] is "url")
                {
                    return Uri.UnescapeDataString(parts[1]);
                }
            }
        }

        return link;
    }

    private static bool IsBing(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && (uri.Host.Equals("bing.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".bing.com", StringComparison.OrdinalIgnoreCase));
}
