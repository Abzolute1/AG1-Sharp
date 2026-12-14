namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// A run of text within a block, with the styles the Markdown gave it. A link keeps its address, which the view offers to
/// open only when the reader asks, never on a single click: the text comes from the model. A line break the model wrote
/// stays in the text as <c>\n</c>.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="Bold">Whether it is strong.</param>
/// <param name="Italic">Whether it is emphasised.</param>
/// <param name="Code">Whether it is inline code.</param>
/// <param name="Target">The address of a link, or null.</param>
/// <param name="Strike">Whether it is struck through.</param>
/// <param name="Image">
/// Whether it is a picture (images out of 2026-12-05): its text is the caption and its target the picture's address. A paragraph's
/// picture is a block of its own; elsewhere it reads as a link.
/// </param>
public sealed record MarkdownRun(string Text, bool Bold = false, bool Italic = false, bool Code = false, string? Target = null, bool Strike = false, bool Image = false)
{
    /// <summary>Whether <paramref name="other"/> has the same styles and address, whatever its text.</summary>
    public bool SameStyle(MarkdownRun other) =>
        other is not null && Bold == other.Bold && Italic == other.Italic && Code == other.Code && Strike == other.Strike && Image == other.Image && string.Equals(Target, other.Target, StringComparison.Ordinal);
}
