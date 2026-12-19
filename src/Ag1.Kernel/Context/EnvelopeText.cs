using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Context;

/// <summary>
/// The content inside an untrusted envelope as it was written (audit 2026-12-02, V12): what <see cref="Envelope"/> put between its opening
/// line and its closing marker, without the line break it adds to content that does not end with one. It reads; it words nothing. A
/// result's artifact holds the same text whenever no occurrence of the boundary had to be replaced in it, which the caller checks by the
/// artifact's digest; then the text is not held twice, once in the message and once beside it, and is not read from the blob store.
/// </summary>
internal static class EnvelopeText
{
    private const string Closing = "</untrusted boundary=\"";
    private const string BytesAttribute = " bytes=\"";

    /// <summary>The content of <paramref name="wrapped"/>; null when it is not an envelope as <see cref="Envelope"/> writes one.</summary>
    public static string? Inner(string wrapped) => TryInner(wrapped, out ReadOnlySpan<char> inner) ? new string(inner) : null;

    /// <summary>Read the text without copying an entire file when only a short preview is needed.</summary>
    public static bool TryInner(string wrapped, out ReadOnlySpan<char> inner)
    {
        inner = default;
        int header = wrapped.IndexOf('\n', StringComparison.Ordinal);
        int closing = wrapped.LastIndexOf(Closing, StringComparison.Ordinal);
        int attribute = header < 0 ? -1 : wrapped.IndexOf(BytesAttribute, 0, header, StringComparison.Ordinal);
        if (header < 0 || closing <= header || attribute < 0)
        {
            return false;
        }

        int from = attribute + BytesAttribute.Length;
        int end = wrapped.IndexOf('"', from);
        if (end < 0 || !int.TryParse(wrapped.AsSpan(from, end - from), NumberStyles.None, CultureInfo.InvariantCulture, out int bytes))
        {
            return false;
        }

        ReadOnlySpan<char> content = wrapped.AsSpan(header + 1, closing - header - 1);
        int count = Encoding.UTF8.GetByteCount(content);
        if (count == bytes)
        {
            inner = content;
            return true;
        }

        if (!content.IsEmpty && content[^1] == '\n' && count - 1 == bytes)
        {
            inner = content[..^1];
            return true;
        }

        return false;
    }
}
