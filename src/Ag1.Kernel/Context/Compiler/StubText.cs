using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// Writes the stub that stands in a projection for a tool result that was moved out of it (design spec
/// §7.12.4). The lines and their order are fixed. Nothing in a stub depends on when it is written: whether the
/// stored result is still current is said in the request's tail, never here.
/// </summary>
internal static class StubText
{
    /// <summary>The first line of every stub.</summary>
    public const string Header = "[stored result: the full text is kept outside this conversation]";

    /// <summary>The last line of every stub.</summary>
    public const string Retrieval = "To get the rest, read this artifact by its id, or search stored results for a distinctive word.";

    /// <summary>How many UTF-16 units the preview shows from each end.</summary>
    public const int PreviewUnits = 180;

    private const string Gap = " ... ";

    /// <summary>The first line of the stub of a page read back from an artifact (plan revision 55, E3).</summary>
    public const string PageHeader = "[prior read evicted: a page of a stored artifact was taken out of this conversation]";

    /// <summary>The last line of the stub of a page.</summary>
    public const string PageRetrieval = "To see it again, read this artifact at that offset.";

    /// <summary>The stub for <paramref name="source"/>.</summary>
    public static string For(StubSource source)
    {
        if (source.Page is { } page)
        {
            // The artifact is the reference: a page needs no preview and no salient lines of its own.
            return string.Create(CultureInfo.InvariantCulture, $"{PageHeader}\nartifact: {source.ArtifactId}\npage: bytes {page.Offset} to {page.Offset + page.Bytes} of {page.Total}\n{PageRetrieval}\n");
        }

        string content = source.Text ?? string.Empty;
        return string.Equals(source.Tool, "read", StringComparison.Ordinal)
            ? Read(source, content)
            : Detail(source, Preview(content), SalientLines.For(source.Tool, content));
    }

    /// <summary>A file read already identifies the file. No lines beyond its two ends are needed.</summary>
    public static string Read(StubSource source, ReadOnlySpan<char> content)
    {
        Span<char> line = stackalloc char[ReadBuffer];
        return TryRead(source, content, line, out int written)
            ? new string(line[..written])
            : Detail(source, Preview(FileExcerpt(source, content)), []);
    }

    internal const int ReadBuffer = 2048;

    /// <summary>Format a normal read into the caller's buffer. Unusually long paths use Detail.</summary>
    internal static bool TryRead(StubSource source, ReadOnlySpan<char> content, Span<char> line, out int written)
    {
        Span<char> buffer = stackalloc char[(2 * PreviewUnits) + Gap.Length];
        int count = Preview(FileExcerpt(source, content), buffer);
        string? file = source.FileReference;
        string? lines = file is null ? null : source.LineRange;
        return line.TryWrite(CultureInfo.InvariantCulture,
            $"{Header}\nartifact: {source.ArtifactId}\ntool: {source.Tool}\nsize: {source.Bytes} bytes\nsha256: {source.Sha256}\n{(file is null ? "" : "source: ")}{file}{(lines is null ? "" : " lines ")}{lines}{(file is null ? "" : "\n")}preview: {buffer[..count]}\n{Retrieval}\n",
            out written);
    }

    // Read already has a source line with the complete path and digest. Keep the beginning
    // of the file in view instead of repeating that header. Only elide an exact match,
    // preserving line ranges, continuation offsets, encoding warnings and arbitrary text.
    private static ReadOnlySpan<char> FileExcerpt(StubSource source, ReadOnlySpan<char> content)
    {
        int end = content.IndexOf('\n');
        if (source.FileReference is not { } file || !file.StartsWith("file:", StringComparison.Ordinal)
            || !content.StartsWith("path: ", StringComparison.Ordinal) || end <= "path: ".Length)
        {
            return content;
        }

        ReadOnlySpan<char> reference = file.AsSpan("file:".Length);
        ReadOnlySpan<char> path = content["path: ".Length..end];
        ReadOnlySpan<char> next = content[(end + 1)..];
        const string header = "sha256: ";
        const string separator = "@sha256:";
        int hash = path.Length + separator.Length;
        return reference.Length == hash + 64 && reference.StartsWith(path) && reference[path.Length..].StartsWith(separator, StringComparison.Ordinal)
            && next.Length > header.Length + 64 && next[header.Length + 64] == '\n' && next.StartsWith(header, StringComparison.Ordinal)
            && next.Slice(header.Length, 64).SequenceEqual(reference[hash..])
                ? next[(header.Length + 65)..] : content;
    }

    private static string Detail(StubSource source, string preview, IReadOnlyList<string> salient)
    {
        var stub = new StringBuilder(768);
        stub.Append(Header).Append('\n');
        stub.Append("artifact: ").Append(source.ArtifactId).Append('\n');
        stub.Append("tool: ").Append(source.Tool).Append('\n');
        stub.Append("size: ").Append(source.Bytes.ToString(CultureInfo.InvariantCulture)).Append(" bytes\n");
        stub.Append("sha256: ").Append(source.Sha256).Append('\n');
        if (source.FileReference is { } file)
        {
            stub.Append("source: ").Append(file).Append(source.LineRange is { } lines ? " lines " + lines : string.Empty).Append('\n');
        }

        stub.Append("preview: ").Append(preview).Append('\n');
        if (salient.Count > 0)
        {
            stub.Append("salient:\n");
            foreach (string line in salient)
            {
                stub.Append("  ").Append(line).Append('\n');
            }
        }

        return stub.Append(Retrieval).Append('\n').ToString();
    }

    /// <summary>The beginning and the end of the text with every run of white space made one space.</summary>
    public static string Preview(ReadOnlySpan<char> text)
    {
        Span<char> buffer = stackalloc char[(2 * PreviewUnits) + Gap.Length];
        int count = Preview(text, buffer);
        return new string(buffer[..count]);
    }

    private static int Preview(ReadOnlySpan<char> text, Span<char> output)
    {
        // Collapse whitespace as Split/Join would, keeping only the two ends of a long output.
        ReadOnlySpan<char> input = text.Trim();
        Span<char> front = output[..(2 * PreviewUnits)];
        int count = 0;
        for (int index = 0; index < input.Length; index++)
        {
            if (count == front.Length)
            {
                return Ends(output, input);
            }

            if (char.IsWhiteSpace(input[index]))
            {
                front[count++] = ' ';
                while (char.IsWhiteSpace(input[index + 1]))
                {
                    index++;
                }
            }
            else
            {
                front[count++] = input[index];
            }
        }

        return count;
    }

    private static int Ends(Span<char> front, ReadOnlySpan<char> input)
    {
        Span<char> back = stackalloc char[PreviewUnits];
        int cursor = input.Length;
        for (int at = back.Length - 1; at >= 0; at--)
        {
            if (char.IsWhiteSpace(input[--cursor]))
            {
                back[at] = ' ';
                while (char.IsWhiteSpace(input[cursor - 1]))
                {
                    cursor--;
                }
            }
            else
            {
                back[at] = input[cursor];
            }
        }

        // Neither cut may fall between the two halves of one character.
        int head = char.IsHighSurrogate(front[PreviewUnits - 1]) ? PreviewUnits - 1 : PreviewUnits;
        int tail = char.IsLowSurrogate(back[0]) ? 1 : 0;
        Gap.AsSpan().CopyTo(front[head..]);
        back[tail..].CopyTo(front[(head + Gap.Length)..]);
        return head + Gap.Length + back.Length - tail;
    }
}
