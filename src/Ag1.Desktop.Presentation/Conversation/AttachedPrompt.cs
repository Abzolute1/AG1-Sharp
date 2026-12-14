using System.Globalization;
using Ag1.Contracts.Tools;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A prompt as the Host journals it with files attached (<see cref="AttachedFileBlocks"/>, 2026-12-03): the owner's words, then the
/// line <see cref="AttachedFileBlocks.Lead"/>, then one block per file that states its own length. The transcript shows the words as the
/// message and the files by their paths in a quiet line; what a file holds is the model's to read, never shown as the owner's words.
/// </summary>
internal static class AttachedPrompt
{
    /// <summary>The owner's words of <paramref name="prompt"/> and the paths of the files attached to it, in order; none when there are none.</summary>
    public static (string Message, IReadOnlyList<string> Files) Split(string prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        prompt = AttachedImageBlocks.Split(prompt).Text;
        int lead = prompt.IndexOf("\n\n" + AttachedFileBlocks.Lead, StringComparison.Ordinal);
        if (lead < 0)
        {
            return (prompt, []);
        }

        var files = new List<string>();
        int at = lead + 2 + AttachedFileBlocks.Lead.Length;
        while ((at = prompt.IndexOf(AttachedFileBlocks.Opening, at, StringComparison.Ordinal)) >= 0)
        {
            // <attached-file path="…" chars="N">, a line feed, N characters, then the closing line: the stated length is skipped whole,
            // so nothing inside a file is taken for another block.
            int pathStart = at + AttachedFileBlocks.Opening.Length;
            int pathEnd = prompt.IndexOf('"', pathStart);
            const string Chars = " chars=\"";
            if (pathEnd < 0 || string.CompareOrdinal(prompt, pathEnd + 1, Chars, 0, Chars.Length) != 0)
            {
                break;
            }

            int countStart = pathEnd + 1 + Chars.Length;
            int countEnd = prompt.IndexOf('"', countStart);
            files.Add(prompt[pathStart..pathEnd]);
            if (countEnd < 0 || !int.TryParse(prompt.AsSpan(countStart, countEnd - countStart), NumberStyles.None, CultureInfo.InvariantCulture, out int chars))
            {
                break;
            }

            at = Math.Min(prompt.Length, countEnd + 3 + chars);
        }

        return (prompt[..lead].TrimEnd(), files);
    }

    /// <summary>The images attached to <paramref name="prompt"/> (images of 2026-12-04), in order, each read through <paramref name="reader"/>.</summary>
    public static IReadOnlyList<ShownImage> Images(string prompt, ImageReader? reader)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return [.. AttachedImageBlocks.Split(prompt).Images.Select(attached => new ShownImage(attached.Image.Name, attached.Image.Digest, attached.Image.Width, attached.Image.Height) { Reader = reader })];
    }

    /// <summary>
    /// A path as the quiet line shows it: as the Host named it, but a copy the Host made into a chat's own folder
    /// (<c>attachments/&lt;session&gt;/notes.txt</c>) by its own name.
    /// </summary>
    public static string Shown(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        const string Copies = "attachments/";
        int slash = path.StartsWith(Copies, StringComparison.Ordinal) ? path.IndexOf('/', Copies.Length) : -1;
        return slash > 0 && path.AsSpan(Copies.Length, slash - Copies.Length).StartsWith("ses_", StringComparison.Ordinal) ? path[(slash + 1)..] : path;
    }
}
