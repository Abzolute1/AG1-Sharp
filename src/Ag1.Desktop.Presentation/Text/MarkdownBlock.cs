namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// One block of a model's Markdown, in a flat list: a list's items, and the paragraphs and code inside them, are blocks of
/// their own with the depth of the list they are in, so that a view lays the whole answer out as one column. Two blocks are
/// equal when everything they show is, so a reader can tell which blocks a new chunk of text changed.
/// </summary>
/// <param name="Kind">What it is.</param>
/// <param name="Runs">Its styled text; empty for code, tables and rules.</param>
/// <param name="Level">A heading's level, 1 to 6; zero for every other block.</param>
/// <param name="Number">A numbered item's number as the model wrote it.</param>
/// <param name="Code">The text of code, exactly as written.</param>
/// <param name="Language">The language a fence names, or empty.</param>
public sealed record MarkdownBlock(MarkdownBlockKind Kind, IReadOnlyList<MarkdownRun> Runs, int Level = 0, int Number = 0, string Code = "", string Language = "")
{
    /// <summary>
    /// How deep in lists it is: for an item, its nesting from 0; for any other block, how many items hold it, so that a
    /// paragraph or code under an item lines up with the item's text.
    /// </summary>
    public int Depth { get; init; }

    /// <summary>How many quotations hold it; zero outside one.</summary>
    public int Quote { get; init; }

    /// <summary>A task item's box: ticked or not; null for every other block.</summary>
    public bool? Checked { get; init; }

    /// <summary>A table's cells; null for every other block.</summary>
    public MarkdownTable? Table { get; init; }

    /// <summary>The block's text without its styles, as a screen reader says it; a link says its words, not its address.</summary>
    public string PlainText => Kind switch
    {
        MarkdownBlockKind.Code => Code,
        MarkdownBlockKind.Rule => string.Empty,
        MarkdownBlockKind.Image => Runs.Count > 0 ? Runs[0].Text : string.Empty,
        MarkdownBlockKind.Table when Table is { } table => string.Join('\n', new[] { table.Header }.Concat(table.Rows).Select(static row => string.Join('\t', row.Select(Plain)))),
        _ => Plain(Runs),
    };

    public bool Equals(MarkdownBlock? other) =>
        other is not null
        && (ReferenceEquals(this, other)
            || (Kind == other.Kind
                && Level == other.Level
                && Number == other.Number
                && Depth == other.Depth
                && Quote == other.Quote
                && Checked == other.Checked
                && string.Equals(Code, other.Code, StringComparison.Ordinal)
                && string.Equals(Language, other.Language, StringComparison.Ordinal)
                && Runs.SequenceEqual(other.Runs)
                && Equals(Table, other.Table)));

    public override int GetHashCode() => HashCode.Combine(Kind, Level, Number, Depth, Quote, Runs.Count, Code.Length);

    /// <summary>The text of <paramref name="runs"/> without styles.</summary>
    internal static string Plain(IReadOnlyList<MarkdownRun> runs) => string.Concat(runs.Select(static run => run.Text));
}
