namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// One line of a unified diff as the approval sheet draws it (v11, stage D), from the escaped value: its kind, the text after its
/// mark, and whether the value had a line break after it, which is drawn as the visible <c>↵</c> (§7.10 rule 2).
/// </summary>
/// <param name="Kind">What the line is.</param>
/// <param name="Text">The line's text after its mark, already escaped.</param>
/// <param name="Broken">Whether a line break followed it in the value.</param>
public sealed record DiffLine(DiffLineKind Kind, string Text, bool Broken)
{
    /// <summary>The mark drawn in the gutter: <c>+</c>, <c>−</c> or nothing.</summary>
    public string Mark => Kind switch
    {
        DiffLineKind.Added => "+",
        DiffLineKind.Removed => "−",
        _ => string.Empty,
    };

    /// <summary>
    /// The lines of <paramref name="shown"/>, a value as <see cref="ApprovalText.Shown"/> gives it. Every character of the value is in
    /// exactly one line's text or mark, and every line break is a line's <see cref="Broken"/>.
    /// </summary>
    public static IReadOnlyList<DiffLine> Parse(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var lines = new List<DiffLine>();
        foreach (string raw in shown.Split('\n'))
        {
            bool broken = raw.EndsWith(ApprovalText.LineBreak, StringComparison.Ordinal);
            string line = broken ? raw[..^ApprovalText.LineBreak.Length] : raw;
            if (line.Length == 0 && !broken)
            {
                // The empty remainder after a last line break.
                continue;
            }

            DiffLineKind kind = line switch
            {
                _ when line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal) => DiffLineKind.Header,
                _ when line.StartsWith("@@", StringComparison.Ordinal) => DiffLineKind.Hunk,
                _ when line.StartsWith('+') => DiffLineKind.Added,
                _ when line.StartsWith('-') => DiffLineKind.Removed,
                _ when line.StartsWith('\\') => DiffLineKind.Note,
                _ => DiffLineKind.Context,
            };
            string text = kind is DiffLineKind.Added or DiffLineKind.Removed || (kind == DiffLineKind.Context && line.StartsWith(' ')) ? line[1..] : line;
            lines.Add(new DiffLine(kind, text, broken));
        }

        return lines;
    }

    /// <summary>How many lines <paramref name="lines"/> adds and removes.</summary>
    public static (int Added, int Removed) Count(IReadOnlyList<DiffLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return (lines.Count(static line => line.Kind == DiffLineKind.Added), lines.Count(static line => line.Kind == DiffLineKind.Removed));
    }
}
