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

        var stub = new StringBuilder();
        stub.Append(Header).Append('\n');
        stub.Append("artifact: ").Append(source.ArtifactId).Append('\n');
        stub.Append("tool: ").Append(source.Tool).Append('\n');
        stub.Append("size: ").Append(source.Bytes.ToString(CultureInfo.InvariantCulture)).Append(" bytes\n");
        stub.Append("sha256: ").Append(source.Sha256).Append('\n');
        if (source.FileReference is { } file)
        {
            stub.Append("source: ").Append(file).Append(source.LineRange is { } lines ? " lines " + lines : string.Empty).Append('\n');
        }

        string text = source.Text ?? string.Empty;
        stub.Append("preview: ").Append(Preview(text)).Append('\n');
        IReadOnlyList<string> salient = SalientLines.For(source.Tool, text);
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
    public static string Preview(string text)
    {
        string flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length <= 2 * PreviewUnits)
        {
            return flat;
        }

        // Neither cut may fall between the two halves of one character.
        int head = char.IsHighSurrogate(flat[PreviewUnits - 1]) ? PreviewUnits - 1 : PreviewUnits;
        int tail = flat.Length - PreviewUnits;
        tail += char.IsLowSurrogate(flat[tail]) ? 1 : 0;
        return string.Concat(flat.AsSpan(0, head), Gap, flat.AsSpan(tail));
    }
}
