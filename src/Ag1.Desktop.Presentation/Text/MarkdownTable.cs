namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// A table of a model's Markdown (GitHub's tables): its header cells, its rows of cells, and each column's alignment. Every
/// row has as many cells as the header: a short row is filled with empty cells and a long one is cut, as GitHub does. Two
/// tables are equal when their cells and alignments are.
/// </summary>
public sealed class MarkdownTable : IEquatable<MarkdownTable>
{
    /// <summary>A table of <paramref name="header"/> and <paramref name="rows"/>, its columns aligned as <paramref name="alignments"/> say.</summary>
    public MarkdownTable(IReadOnlyList<MarkdownAlignment> alignments, IReadOnlyList<IReadOnlyList<MarkdownRun>> header, IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownRun>>> rows)
    {
        ArgumentNullException.ThrowIfNull(alignments);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(rows);
        Alignments = alignments;
        Header = header;
        Rows = rows;
    }

    /// <summary>Each column's alignment, one per column.</summary>
    public IReadOnlyList<MarkdownAlignment> Alignments { get; }

    /// <summary>The header's cells, one per column.</summary>
    public IReadOnlyList<IReadOnlyList<MarkdownRun>> Header { get; }

    /// <summary>The rows below the header, each with one cell per column.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownRun>>> Rows { get; }

    /// <summary>How many columns it has.</summary>
    public int Columns => Alignments.Count;

    public bool Equals(MarkdownTable? other) =>
        other is not null
        && (ReferenceEquals(this, other)
            || (Alignments.SequenceEqual(other.Alignments)
                && Cells(Header, other.Header)
                && Rows.Count == other.Rows.Count
                && Rows.Zip(other.Rows).All(static pair => Cells(pair.First, pair.Second))));

    public override bool Equals(object? obj) => Equals(obj as MarkdownTable);

    public override int GetHashCode() => HashCode.Combine(Columns, Rows.Count);

    private static bool Cells(IReadOnlyList<IReadOnlyList<MarkdownRun>> one, IReadOnlyList<IReadOnlyList<MarkdownRun>> other) =>
        one.Count == other.Count && one.Zip(other).All(static pair => pair.First.SequenceEqual(pair.Second));
}
