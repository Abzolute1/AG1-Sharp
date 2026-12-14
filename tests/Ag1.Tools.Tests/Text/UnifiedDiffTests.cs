using Ag1.Tools.Text;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace Ag1.Tools.Tests.Text;

/// <summary>design spec §7.10, P3.4 contract 8: the diff an approver sees is complete and is exactly the change.</summary>
public sealed class UnifiedDiffTests
{
    private const string Replay = "(20261116,104729)";

    [Fact]
    public void A_change_in_the_middle_is_one_hunk_with_three_lines_of_context()
    {
        string before = string.Concat(Enumerable.Range(1, 12).Select(static n => $"line {n}\n"));
        string after = before.Replace("line 6\n", "line six\nline 6b\n", StringComparison.Ordinal);

        string diff = UnifiedDiff.Create("src\\notes.txt", before, after);

        Assert.Equal(
            "--- a/src/notes.txt\n+++ b/src/notes.txt\n@@ -3,7 +3,8 @@\n line 3\n line 4\n line 5\n-line 6\n+line six\n+line 6b\n line 7\n line 8\n line 9\n",
            diff);
    }

    [Fact]
    public void Changes_far_apart_are_separate_hunks_and_close_ones_share_one()
    {
        string before = string.Concat(Enumerable.Range(1, 30).Select(static n => $"{n}\n"));

        string far = UnifiedDiff.Create("f", before, before.Replace("\n2\n", "\ntwo\n", StringComparison.Ordinal).Replace("\n20\n", "\ntwenty\n", StringComparison.Ordinal));
        string close = UnifiedDiff.Create("f", before, before.Replace("\n2\n", "\ntwo\n", StringComparison.Ordinal).Replace("\n8\n", "\neight\n", StringComparison.Ordinal));

        Assert.Equal(2, far.Split("@@ -").Length - 1);
        Assert.Contains("@@ -1,5 +1,5 @@", far, StringComparison.Ordinal);
        Assert.Contains("@@ -17,7 +17,7 @@", far, StringComparison.Ordinal);
        Assert.Equal(1, close.Split("@@ -").Length - 1);
        Assert.Contains("@@ -1,11 +1,11 @@", close, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_file_is_all_additions_and_an_emptied_one_all_removals()
    {
        Assert.Equal("--- /dev/null\n+++ b/new.txt\n@@ -0,0 +1,2 @@\n+a\n+b\n", UnifiedDiff.Create("new.txt", before: null, "a\nb\n"));
        Assert.Equal("--- /dev/null\n+++ b/empty.txt\n", UnifiedDiff.Create("empty.txt", before: null, string.Empty));
        Assert.Equal("--- a/old.txt\n+++ b/old.txt\n@@ -1,2 +0,0 @@\n-a\n-b\n", UnifiedDiff.Create("old.txt", "a\nb\n", string.Empty));
    }

    [Fact]
    public void Text_that_does_not_change_has_an_empty_diff()
    {
        Assert.Equal(string.Empty, UnifiedDiff.Create("same.txt", "a\nb\n", "a\nb\n"));
        Assert.Equal(string.Empty, UnifiedDiff.Create("same.txt", string.Empty, string.Empty));
    }

    [Fact]
    public void A_missing_final_line_feed_is_marked_and_adding_one_is_a_change()
    {
        string added = UnifiedDiff.Create("f", "a\nb", "a\nb\n");
        string removed = UnifiedDiff.Create("f", "a\nb\n", "a\nb");
        string kept = UnifiedDiff.Create("f", "a\nb", "A\nb");

        Assert.Equal("--- a/f\n+++ b/f\n@@ -1,2 +1,2 @@\n a\n-b\n\\ No newline at end of file\n+b\n", added);
        Assert.Equal("--- a/f\n+++ b/f\n@@ -1,2 +1,2 @@\n a\n-b\n+b\n\\ No newline at end of file\n", removed);
        Assert.Equal("--- a/f\n+++ b/f\n@@ -1,2 +1,2 @@\n-a\n+A\n b\n\\ No newline at end of file\n", kept);
    }

    [Fact]
    public void A_change_of_line_endings_shows_every_line_as_changed()
    {
        string diff = UnifiedDiff.Create("f", "a\r\nb\r\n", "a\nb\n");

        Assert.Equal("--- a/f\n+++ b/f\n@@ -1,2 +1,2 @@\n-a\r\n-b\r\n+a\n+b\n", diff);
    }

    [Fact]
    public void Texts_that_differ_in_more_lines_than_the_search_covers_are_still_diffed_completely()
    {
        string before = "head\n" + string.Concat(Enumerable.Range(0, 1_500).Select(static n => $"old {n}\n")) + "tail\n";
        string after = "head\n" + string.Concat(Enumerable.Range(0, 1_500).Select(static n => $"new {n}\n")) + "tail\n";

        string diff = UnifiedDiff.Create("big.txt", before, after);

        Assert.Equal(after, Patch.Apply(before, diff));
        Assert.Contains("@@ -1,1502 +1,1502 @@", diff, StringComparison.Ordinal);
        Assert.Equal(1_500, diff.Split('\n').Count(static line => line.StartsWith("-old", StringComparison.Ordinal)));
    }

    [Property(MaxTest = 500, Replay = Replay)]
    public Property Applying_the_diff_to_the_old_text_gives_the_new_text()
    {
        Gen<string> line = Gen.Elements("a", "b", "c", string.Empty, "x y", "tab\there", "cr\r");
        Gen<string> text = from lines in Gen.ListOf(line)
                           from terminated in Gen.Elements(true, false)
                           select string.Join('\n', lines) + (terminated && lines.Count > 0 ? "\n" : string.Empty);

        return Prop.ForAll(text.ToArbitrary(), text.ToArbitrary(), static (before, after) =>
        {
            string diff = UnifiedDiff.Create("f.txt", before, after);
            return string.Equals(before, after, StringComparison.Ordinal) ? diff.Length == 0 : string.Equals(Patch.Apply(before, diff), after, StringComparison.Ordinal);
        });
    }
}
