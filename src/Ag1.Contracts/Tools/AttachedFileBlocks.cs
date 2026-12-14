using System.Globalization;

namespace Ag1.Contracts.Tools;

/// <summary>
/// Files attached to a prompt (2026-12-03), as the Host places them in the prompt a turn journals: after the owner's words, a line
/// <see cref="Lead"/>, then per file a block that states its own length, <c>&lt;attached-file path="…" chars="N"&gt;</c>, a line feed,
/// exactly N characters of the <c>read</c> tool's data for the file (its JSON), a line feed, <c>&lt;/attached-file&gt;</c>. Since the length
/// is stated, nothing in the file can end its block early. The Kernel gives the model each block as the <c>read</c> result it is, in its
/// untrusted-content envelope; a client shows the owner's words before the lead line, and the files by their paths.
/// </summary>
public static class AttachedFileBlocks
{
    /// <summary>The line before the first block.</summary>
    public const string Lead = "Attached files, as read returns them:";

    /// <summary>What a block starts with, at the start of a line.</summary>
    public const string Opening = "<attached-file path=\"";

    /// <summary>What ends a block, right after its stated characters.</summary>
    public const string Closing = "\n</attached-file>";

    /// <summary>The block of the file at <paramref name="path"/>, whose <c>read</c> data is <paramref name="readData"/> (JSON).</summary>
    /// <exception cref="ArgumentException">The path holds a quote or a control character.</exception>
    public static string Block(string path, string readData)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(readData);
        if (path.Contains('"', StringComparison.Ordinal) || path.Any(char.IsControl))
        {
            throw new ArgumentException("A path in a block holds no quote and no control character.", nameof(path));
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Opening}{path}\" chars=\"{readData.Length}\">\n{readData}{Closing}");
    }
}
