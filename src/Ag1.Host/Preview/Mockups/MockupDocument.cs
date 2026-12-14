using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Ag1.Host.Preview.Mockups;

/// <summary>
/// A mockup as the board serves it (the mockup tool, 2026-12-10): one complete, self-contained document, so that a mockup saved from the
/// board stands alone. A fragment is wrapped in a document whose head inlines the base stylesheet (the desktop's design tokens as CSS
/// variables, light and dark, and quiet defaults for bare elements) and the small script that defines <c>sendPrompt</c>. A complete HTML
/// document or an SVG document is served as the model wrote it, with only that script added: in the head of an HTML document, and as the
/// last child of an SVG's root.
/// </summary>
internal static partial class MockupDocument
{
    /// <summary>The base stylesheet of a fragment.</summary>
    public static string Style => Resources.Value.Style;

    /// <summary>The script that defines <c>sendPrompt</c>.</summary>
    public static string Script => Resources.Value.Script;

    private static readonly Lazy<(string Style, string Script)> Resources = new(static () => (Read("mockup.css"), Read("mockup.js")));

    /// <summary>What <paramref name="html"/> is: an SVG document, a complete HTML document, or a fragment to be wrapped.</summary>
    public static MockupKind KindOf(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        string start = Head(html);
        if (SvgStart().IsMatch(start))
        {
            return MockupKind.Svg;
        }

        return DocumentStart().IsMatch(start) ? MockupKind.Document : MockupKind.Fragment;
    }

    /// <summary>The document served for <paramref name="html"/> of <paramref name="kind"/>, titled <paramref name="title"/> when it is a fragment.</summary>
    public static string Of(string html, MockupKind kind, string title)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(title);
        return kind switch
        {
            MockupKind.Svg => IntoSvg(html),
            MockupKind.Document => IntoDocument(html),
            _ => Wrapped(html, title),
        };
    }

    private static string Wrapped(string fragment, string title) =>
        new StringBuilder(fragment.Length + 8_192)
            .Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
            .Append("<title>").Append(WebUtility.HtmlEncode(title)).Append("</title>\n")
            .Append("<style>\n").Append(Style).Append("</style>\n")
            .Append("<script>\n").Append(Script).Append("</script>\n")
            .Append("</head>\n<body>\n")
            .Append(fragment)
            .Append("\n</body>\n</html>\n")
            .ToString();

    /// <summary>The script, first in the document's head; after <c>&lt;html&gt;</c> when it has no head; first of all when it has neither.</summary>
    private static string IntoDocument(string document)
    {
        string tag = "<script>\n" + Script + "</script>\n";
        Match at = HeadTag().Match(document);
        if (!at.Success)
        {
            at = HtmlTag().Match(document);
        }

        return at.Success ? document.Insert(at.Index + at.Length, "\n" + tag) : tag + document;
    }

    /// <summary>The script, as the last child of the SVG's root, its text in a CDATA section; an SVG without its end tag is left as it is.</summary>
    private static string IntoSvg(string svg)
    {
        int end = svg.LastIndexOf("</svg", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? svg : svg.Insert(end, "<script><![CDATA[\n" + Script.Replace("]]>", "]]]]><![CDATA[>", StringComparison.Ordinal) + "]]></script>\n");
    }

    /// <summary>The start of the text, without leading white space and comments, enough to say what it is.</summary>
    private static string Head(string html)
    {
        string text = html.TrimStart('﻿').TrimStart();
        while (text.StartsWith("<!--", StringComparison.Ordinal) && text.IndexOf("-->", StringComparison.Ordinal) is var end and >= 0)
        {
            text = text[(end + 3)..].TrimStart();
        }

        return text.Length <= 512 ? text : text[..512];
    }

    private static string Read(string name)
    {
        using Stream stream = typeof(MockupDocument).Assembly.GetManifestResourceStream("Ag1.Host.Board." + name)
            ?? throw new InvalidOperationException("The mockup's " + name + " is not in the Host.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"^(<\?xml\b[^>]*>\s*)?(<!DOCTYPE\s+svg\b[^>]*>\s*)?<svg\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 200)]
    private static partial Regex SvgStart();

    [GeneratedRegex(@"^(<!DOCTYPE\s+html\b|<html\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 200)]
    private static partial Regex DocumentStart();

    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex HeadTag();

    [GeneratedRegex(@"<html\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex HtmlTag();
}
