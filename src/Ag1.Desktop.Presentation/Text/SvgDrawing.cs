using System.Text;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>A model's SVG drawing after <see cref="SvgCleaner.Clean"/>: what is safe to draw, at what size, or why it is not drawn.</summary>
/// <param name="Svg">
/// The cleaned document as UTF-8 bytes for WinUI's <c>SvgImageSource</c>, with its width, height and viewBox written on its
/// root; null when nothing could be drawn. Read-only memory rather than an array, which a record would let anyone change.
/// </param>
/// <param name="Width">The width to draw it at, in device-independent pixels; 0 when <paramref name="Svg"/> is null.</param>
/// <param name="Height">The height to draw it at, in device-independent pixels; 0 when <paramref name="Svg"/> is null.</param>
/// <param name="Problem">One plain sentence saying why it is not drawn; null when it is.</param>
/// <param name="DroppedText">Whether some of the drawing's text could not be placed and is left out (<see cref="SvgCleaner.TextLeftOut"/>).</param>
public sealed record SvgDrawing(ReadOnlyMemory<byte>? Svg, double Width, double Height, string? Problem, bool DroppedText)
{
    // The longest list of a drawing's words its accessible name holds.
    private const int MostWords = 300;

    /// <summary>The drawing's text, laid over the picture since its renderer draws none (D-P8-82); in the order it is drawn.</summary>
    public IReadOnlyList<SvgText> Texts { get; init; } = [];

    /// <summary>From the drawing's own units to its box of <see cref="Width"/> by <see cref="Height"/>, as its viewBox maps them.</summary>
    public SvgMatrix View { get; init; } = SvgMatrix.Identity;

    /// <summary>The drawing as it is saved: <see cref="Svg"/> with its text written back as SVG text; null when nothing could be drawn.</summary>
    public ReadOnlyMemory<byte>? File { get; init; }

    /// <summary>The words the drawing shows, line by line, for its accessible name; empty when it shows none.</summary>
    public string Words
    {
        get
        {
            var words = new StringBuilder();
            foreach (SvgTextChunk chunk in Texts.SelectMany(static text => text.Chunks))
            {
                string line = string.Concat(chunk.Runs.Where(static run => run.Seen).Select(static run => run.Text)).Trim();
                if (line.Length > 0)
                {
                    words.Append(words.Length > 0 ? ", " : string.Empty).Append(line);
                }

                if (words.Length > MostWords)
                {
                    return string.Concat(words.ToString(0, MostWords).TrimEnd(), "…");
                }
            }

            return words.ToString();
        }
    }
}
