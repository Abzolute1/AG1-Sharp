using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// An edit's diff line by line (the polish pass of 2026-12-03): lines both sides keep are unchanged, a long unchanged run folds to its
/// ends and a gap that counts it, and an edit that kept almost nothing reads as what it replaced and the new text.
/// </summary>
public sealed class LineDiffTests
{
    [Fact]
    public void Kept_lines_are_unchanged_and_a_change_shows_its_removed_lines_before_its_added_ones()
    {
        IReadOnlyList<DiffLine> lines = LineDiff.Of(["one", "two", "three"], ["one", "2", "three"]);

        Assert.Equal([(DiffLineKind.Unchanged, "one"), (DiffLineKind.Removed, "two"), (DiffLineKind.Added, "2"), (DiffLineKind.Unchanged, "three")], lines.Select(static line => (line.Kind, line.Text)));
    }

    [Fact]
    public void A_long_unchanged_run_folds_to_its_ends_and_a_gap_that_counts_it()
    {
        string[] middle = [.. Enumerable.Range(1, 10).Select(static number => "kept " + number.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        IReadOnlyList<DiffLine> lines = LineDiff.Of(["old start", .. middle, "old end"], ["new start", .. middle, "new end"]);

        Assert.Equal(
            [
                (DiffLineKind.Removed, "old start"), (DiffLineKind.Added, "new start"),
                (DiffLineKind.Unchanged, "kept 1"), (DiffLineKind.Unchanged, "kept 2"),
                (DiffLineKind.Gap, "6 unchanged lines"),
                (DiffLineKind.Unchanged, "kept 9"), (DiffLineKind.Unchanged, "kept 10"),
                (DiffLineKind.Removed, "old end"), (DiffLineKind.Added, "new end"),
            ],
            lines.Select(static line => (line.Kind, line.Text)));
    }

    [Fact]
    public void An_edit_that_kept_almost_nothing_reads_as_what_it_replaced_then_the_new_text()
    {
        IReadOnlyList<DiffLine> lines = LineDiff.Of(["a", "b", "c", "d", "e"], ["v", "w", "x", "y", "z", "a"]);

        Assert.Equal((DiffLineKind.Note, "Replaced 5 lines with these 6"), (lines[0].Kind, lines[0].Text));
        Assert.Equal(["v", "w", "x", "y", "z", "a"], lines.Skip(1).Select(static line => line.Text), StringComparer.Ordinal);
        Assert.All(lines.Skip(1), static line => Assert.Equal(DiffLineKind.Added, line.Kind));
        Assert.True(LineDiff.IsRewrite(5, 6, 1));
        Assert.False(LineDiff.IsRewrite(2, 2, 0));
        Assert.False(LineDiff.IsRewrite(8, 8, 2));
    }
}
