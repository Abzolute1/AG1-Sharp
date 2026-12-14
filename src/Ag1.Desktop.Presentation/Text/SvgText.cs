namespace Ag1.Desktop.Presentation.Text;

/// <summary>One <c>text</c> element of a drawing, read as plain data to be laid over the drawn picture.</summary>
/// <param name="Transform">From its own units to the drawing's: its transform and every group's around it.</param>
/// <param name="Chunks">Its lines, at least one.</param>
public sealed record SvgText(SvgMatrix Transform, IReadOnlyList<SvgTextChunk> Chunks)
{
    /// <summary>Its runs in the order they are drawn.</summary>
    public IEnumerable<SvgTextRun> Runs => Chunks.SelectMany(static chunk => chunk.Runs);
}
