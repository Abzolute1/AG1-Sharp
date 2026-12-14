using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.Preview.Board;

/// <summary>
/// What the head of a mockup's file says of it (design spec P9.0b, plan revision 177): the size it was drawn for and its title. Only
/// the first <see cref="MostBytes"/> bytes are read. An HTML mockup names its size with
/// <c>&lt;meta name="ag1s-frame" content="width=390,height=844"&gt;</c>; an SVG mockup by its root element's <c>width</c> and
/// <c>height</c> in pixels, or else its <c>viewBox</c>. A size out of bounds, or none, is the default, a desktop window of 1280 by 800.
/// The title is the HTML's <c>&lt;title&gt;</c> or the SVG's first <c>&lt;title&gt;</c>, as plain text. A head that cannot be read in time
/// is the default's.
/// </summary>
/// <param name="Width">The width the mockup was drawn for.</param>
/// <param name="Height">The height the mockup was drawn for.</param>
/// <param name="Title">Its title, or empty.</param>
internal sealed partial record MockupHead(int Width, int Height, string Title)
{
    /// <summary>The most bytes of a file read for its head.</summary>
    public const int MostBytes = 16 * 1024;

    /// <summary>The head of a mockup that says nothing of itself.</summary>
    public static MockupHead Default { get; } = new(BoardLayouts.DefaultWidth, BoardLayouts.DefaultHeight, string.Empty);

    /// <summary>The head of a file whose first bytes are <paramref name="start"/>; <paramref name="svg"/> for an SVG file.</summary>
    public static MockupHead Of(ReadOnlySpan<byte> start, bool svg)
    {
        try
        {
            return Read(Encoding.UTF8.GetString(start[..Math.Min(start.Length, MostBytes)]), svg);
        }
        catch (RegexMatchTimeoutException)
        {
            return Default;
        }
    }

    private static MockupHead Read(string text, bool svg)
    {
        (int Width, int Height)? size = Declared(text);
        if (size is null && svg && SvgRoot().Match(text) is { Success: true } root)
        {
            size = Pair(Pixels(Attribute(root.Value, "width")), Pixels(Attribute(root.Value, "height")));
            if (size is null && Attribute(root.Value, "viewBox") is { } box && box.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries) is [_, _, var w, var h])
            {
                size = Pair(Pixels(w), Pixels(h));
            }
        }

        string title = TitleOf().Match(text) is { Success: true } found ? Plain(found.Groups["text"].Value) : string.Empty;
        return new MockupHead(size?.Width ?? BoardLayouts.DefaultWidth, size?.Height ?? BoardLayouts.DefaultHeight, title);
    }

    /// <summary>
    /// Whether the text whose first bytes are <paramref name="start"/> declares its size with the <c>ag1s-frame</c> meta, in bounds (the mockup
    /// tool, 2026-12-10): a fragment that does is drawn at that size, one that does not is measured.
    /// </summary>
    public static bool Declares(ReadOnlySpan<byte> start)
    {
        try
        {
            return Declared(Encoding.UTF8.GetString(start[..Math.Min(start.Length, MostBytes)])) is not null;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>The size the <c>ag1s-frame</c> meta declares, in either attribute order; null when there is none in bounds.</summary>
    private static (int Width, int Height)? Declared(string text)
    {
        foreach (Match meta in Meta().Matches(text))
        {
            if (!string.Equals(Attribute(meta.Value, "name"), "ag1s-frame", StringComparison.OrdinalIgnoreCase) || Attribute(meta.Value, "content") is not { } content)
            {
                continue;
            }

            string? width = null;
            string? height = null;
            foreach (string part in content.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                string[] pair = part.Split('=', 2);
                if (pair.Length == 2 && pair[0].Trim().Equals("width", StringComparison.OrdinalIgnoreCase))
                {
                    width = pair[1].Trim();
                }
                else if (pair.Length == 2 && pair[0].Trim().Equals("height", StringComparison.OrdinalIgnoreCase))
                {
                    height = pair[1].Trim();
                }
            }

            return Pair(Pixels(width), Pixels(height));
        }

        return null;
    }

    private static (int, int)? Pair(int? width, int? height) => width is { } w && height is { } h ? (w, h) : null;

    /// <summary>A length in pixels within a frame's bounds: a plain number or one ending in <c>px</c>; null for anything else.</summary>
    private static int? Pixels(string? value)
    {
        string? number = value?.Trim();
        if (number is null)
        {
            return null;
        }

        number = number.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? number[..^2] : number;
        return double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double pixels) && BoardLayouts.IsSide(Math.Round(pixels))
            ? (int)Math.Round(pixels)
            : null;
    }

    private static string? Attribute(string tag, string name)
    {
        Match match = AttributeOf().Match(tag[1..]);
        for (; match.Success; match = match.NextMatch())
        {
            if (match.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return WebUtility.HtmlDecode(match.Groups["value"].Value);
            }
        }

        return null;
    }

    /// <summary>A title as one line of plain text, entities decoded, at most <see cref="BoardLayouts.LongestTitle"/> characters.</summary>
    private static string Plain(string title)
    {
        string text = string.Join(' ', WebUtility.HtmlDecode(title).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        text = new string([.. text.Where(static c => !char.IsControl(c))]);
        return text.Length <= BoardLayouts.LongestTitle ? text : text[..BoardLayouts.LongestTitle];
    }

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex Meta();

    [GeneratedRegex(@"<svg\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex SvgRoot();

    [GeneratedRegex(@"<title\b[^>]*>(?<text>[^<]{0,400})</title>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 200)]
    private static partial Regex TitleOf();

    [GeneratedRegex(@"\s(?<name>[A-Za-z][\w:-]*)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'>]+))", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 200)]
    private static partial Regex AttributeOf();
}
