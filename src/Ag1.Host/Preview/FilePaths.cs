using System.Text;
using Ag1.Domain.Containment;

namespace Ag1.Host.Preview;

/// <summary>
/// The path of the folder a request's target names (design spec P9.0, plan revision 167): its path part, percent-decoded strictly as
/// UTF-8, a folder's address meaning its <c>index.html</c>, and judged by the same lexical rules as every tool's path (§7.7 PA-2). The
/// workspace's handle then resolves it component by component. Anything else is refused: no <c>..</c> or <c>.</c>, no backslash, no
/// drive, no UNC, no stream, no device name, no control character, nothing under <c>.git</c> or <c>.ag1s</c>.
/// </summary>
internal static class FilePaths
{
    private static readonly string[] Hidden = [".git", ".ag1s"];

    /// <summary>The relative path <paramref name="target"/> names, with <c>/</c> between components; null when it is refused.</summary>
    public static string? Resolve(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.StartsWith('/') || target.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        int end = target.IndexOfAny(['?', '#']);
        string raw = end < 0 ? target : target[..end];
        if (Decode(raw[1..]) is not { } path || path.Contains('\\', StringComparison.Ordinal) || path.Any(char.IsControl) || path.StartsWith('/'))
        {
            return null;
        }

        path = path.Length == 0 || path.EndsWith('/') ? path + "index.html" : path;
        return WorkspacePath.TryParse(path, out WorkspacePath? parsed, out _) && !Hidden.Contains(parsed.Components[0], StringComparer.OrdinalIgnoreCase)
            ? string.Join('/', parsed.Components)
            : null;
    }

    /// <summary>The percent-decoded text, or null when an escape is broken or the bytes are not UTF-8.</summary>
    internal static string? Decode(string text)
    {
        var bytes = new List<byte>(text.Length);
        for (int at = 0; at < text.Length; at++)
        {
            char c = text[at];
            if (c == '%')
            {
                if (at + 2 >= text.Length || !Uri.IsHexDigit(text[at + 1]) || !Uri.IsHexDigit(text[at + 2]))
                {
                    return null;
                }

                bytes.Add((byte)((Uri.FromHex(text[at + 1]) << 4) | Uri.FromHex(text[at + 2])));
                at += 2;
            }
            else if (c > 0x7E || c < 0x21)
            {
                return null;
            }
            else
            {
                bytes.Add((byte)c);
            }
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString([.. bytes]);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
