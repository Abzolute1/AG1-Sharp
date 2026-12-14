namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// A generated Markdown text and a way to cut it into chunks, both from one seed: the text is made of the pieces models write
/// and the pieces that make Markdown hard (markers, fences, pipes, brackets, escapes, line ends), so that every rule of the
/// parser meets every other. FsCheck prints the seed of a failing case, which reproduces it.
/// </summary>
/// <param name="Seed">The seed.</param>
public sealed record MarkdownCase(int Seed)
{
    private static readonly string[] Pieces =
    [
        "# ", "## ", "#### ", "- ", "  - ", "    - ", "* ", "+ ", "1. ", "2) ", "10. ", "> ", ">> ", "```", "```cs\n", "~~~\n", "````", "|", "| a | b |\n",
        "|---|:-:|\n", "|--|\n", "---\n", "***", "___", "**", "*", "_", "__", "~~", "~", "`", "``", "[", "]", "(", ")", "](https://e.org/x)", "![",
        "https://x.org/a_b?c=(d).", "www.e.org", "<https://e.org>", "<a@b.c>", "<b>", "\\", "\\*", "\n", "\n\n", "\r\n", " ", "  ", "\t", "word",
        "two words", "a", "b", ":", "-", "[ ] ", "[x] ", "!", "&amp;", "é", "😀", "<svg ", "<SVG>\n", "<svg/>", "</svg>", "</svg>\n", "<path d=\"M0 0\"/>",
    ];

    /// <summary>The text: up to 120 pieces.</summary>
    public string Text
    {
        get
        {
            var random = new Xorshift(Seed);
            int count = random.Next(120);
            return string.Concat(Enumerable.Range(0, count).Select(_ => Pieces[random.Next(Pieces.Length)]));
        }
    }

    /// <summary>The text cut into chunks of 1 to 12 characters, or the whole of it now and then.</summary>
    public IReadOnlyList<string> Chunks()
    {
        string text = Text;
        var random = new Xorshift(Seed ^ 0x5bd1e995);
        var chunks = new List<string>();
        int at = 0;
        while (at < text.Length)
        {
            int length = Math.Min(text.Length - at, random.Next(10) == 0 ? text.Length : 1 + random.Next(12));
            chunks.Add(text.Substring(at, length));
            at += length;
        }

        return chunks;
    }

    /// <summary>A small generator of the test's own, the platform's being banned for determinism (§10.3).</summary>
    private sealed class Xorshift(int seed)
    {
        private uint _state = (uint)seed | 1;

        public int Next(int bound)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)(_state % (uint)bound);
        }
    }
}
