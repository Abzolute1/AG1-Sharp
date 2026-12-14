using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Unicode;

namespace Ag1.Host.Preview;

/// <summary>
/// A file of the folder shown read-only as text in the preview pane (the session panel's Outputs, row D-P8-118): its lines numbered in a
/// monospace column on the app's dark ground, every character escaped, under a policy that runs no script and loads nothing. A file that
/// is not UTF-8 text, or is larger than <see cref="MaxBytes"/>, is one quiet sentence instead.
/// </summary>
internal static class TextView
{
    /// <summary>The largest file shown as text.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The page's own rules: its inline style alone; no script, no request of any kind.</summary>
    public const string Policy = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    private const string Style =
        ":root{color-scheme:dark}html,body{margin:0;background:#141414;color:#ededed}"
        + "body{font:12px/18px \"Cascadia Mono\",Consolas,monospace}"
        + "p.note{font:13px/20px \"Segoe UI Variable Text\",\"Segoe UI\",sans-serif;color:#a6a6a6;margin:16px}"
        + "table{border-collapse:collapse;margin:12px 0;min-width:100%}"
        + "td.n{color:#6e6e6e;text-align:right;padding:0 12px 0 16px;-webkit-user-select:none;user-select:none;vertical-align:top;width:1%}"
        + "td.l{white-space:pre;padding:0 16px 0 0;tab-size:4}";

    /// <summary>The page for the file whose bytes are <paramref name="bytes"/> and whose path is <paramref name="path"/>.</summary>
    public static byte[] Page(string path, byte[]? bytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        var page = new StringBuilder(bytes is null ? 512 : bytes.Length * 2);
        page.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(path)).Append("</title><style>").Append(Style).Append("</style></head><body>");
        if (bytes is null)
        {
            page.Append("<p class=\"note\">This file is larger than 2 MB, so it is not shown as text.</p>");
        }
        else if (Text(bytes) is not { } text)
        {
            page.Append("<p class=\"note\">This file is not text, so it is not shown here.</p>");
        }
        else
        {
            Lines(page, text);
        }

        return Encoding.UTF8.GetBytes(page.Append("</body></html>").ToString());
    }

    /// <summary>The bytes as UTF-8 text, a leading byte order mark left out; null when they are not text.</summary>
    internal static string? Text(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ReadOnlySpan<byte> body = bytes.AsSpan().StartsWith("﻿"u8) ? bytes.AsSpan(3) : bytes;
        if (body.Contains((byte)0) || !Utf8.IsValid(body))
        {
            return null;
        }

        return Encoding.UTF8.GetString(body);
    }

    private static void Lines(StringBuilder page, string text)
    {
        page.Append("<table>");
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int count = lines.Length > 1 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        for (int index = 0; index < count; index++)
        {
            page.Append("<tr><td class=\"n\">").Append((index + 1).ToString(CultureInfo.InvariantCulture)).Append("</td><td class=\"l\">")
                .Append(WebUtility.HtmlEncode(lines[index])).Append("</td></tr>");
        }

        page.Append("</table>");
    }
}
