namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// A line of a drawing's text, SVG's text chunk: runs drawn one after the other from one position, anchored together.
/// </summary>
/// <param name="X">Where it is anchored across, in its text's units; null to go on from where the chunk before it ended.</param>
/// <param name="Y">Where its baseline is, in its text's units; null to go on from where the chunk before it ended.</param>
/// <param name="Anchor">How the whole line stands against <paramref name="X"/>.</param>
/// <param name="Runs">Its runs, at least one.</param>
public sealed record SvgTextChunk(double? X, double? Y, SvgTextAnchor Anchor, IReadOnlyList<SvgTextRun> Runs);
