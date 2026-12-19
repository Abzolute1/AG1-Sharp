using Ag1.Domain.Errors;
using Ag1.Tools.Arguments;
using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Text;

/// <summary>design spec P3.4 contract 8: an edit is applied only where its old text occurs exactly; otherwise advice, and no change.</summary>
public sealed class EditEngineTests
{
    private const string Source = "int Add(int a, int b)\n{\n    return a + b;\n}\n\nint Sub(int a, int b)\n{\n    return a - b;\n}\n";

    [Fact]
    public void An_edit_replaces_the_one_exact_occurrence()
    {
        EditOutcome outcome = EditEngine.Apply(Source, [new EditStep("return a + b;", "return checked(a + b);")]);

        Assert.Null(outcome.Failure);
        Assert.Equal(Source.Replace("return a + b;", "return checked(a + b);", StringComparison.Ordinal), outcome.Text);
        Assert.Equal((1, -1), (outcome.Replacements, outcome.FailedEdit));
    }

    [Fact]
    public void Edits_apply_in_order_each_to_the_result_of_the_one_before()
    {
        EditOutcome outcome = EditEngine.Apply("one two", [new EditStep("one", "two"), new EditStep("two", "3", ReplaceAll: true)]);

        Assert.Equal(("3 3", 3), (outcome.Text, outcome.Replacements));
    }

    [Fact]
    public void Text_that_occurs_more_than_once_needs_replace_all()
    {
        EditOutcome ambiguous = EditEngine.Apply(Source, [new EditStep("(int a, int b)", "(long a, long b)")]);
        EditOutcome all = EditEngine.Apply(Source, [new EditStep("(int a, int b)", "(long a, long b)", ReplaceAll: true)]);

        Assert.Equal((ErrorCodes.EditAmbiguous.Value, ErrorClass.Validation, 0), (ambiguous.Failure!.Code, ambiguous.Failure.Class, ambiguous.FailedEdit));
        Assert.Contains("occurs 2 times", ambiguous.Failure.Message, StringComparison.Ordinal);
        Assert.Equal(Source, ambiguous.Text);
        Assert.Equal(2, all.Replacements);
        Assert.DoesNotContain("int a", all.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_that_does_not_occur_changes_nothing_and_names_the_places_that_match_apart_from_whitespace()
    {
        EditOutcome outcome = EditEngine.Apply(Source, [new EditStep("return a + b;", "x"), new EditStep("{\n  return   a - b ;\n}", "y")]);

        Assert.Equal((ErrorCodes.EditNoMatch.Value, 1, Source), (outcome.Failure!.Code, outcome.FailedEdit, outcome.Text));
        Assert.Contains("Edit 1 cannot be applied", outcome.Failure.Message, StringComparison.Ordinal);
        Assert.Equal(new EditCandidate(7, "{\n    return a - b;\n}"), Assert.Single(outcome.Candidates));
    }

    [Fact]
    public void At_most_three_candidates_are_named_and_none_when_nothing_is_close()
    {
        string repeated = string.Concat(Enumerable.Repeat("  value = 1;\n", 5));

        EditOutcome many = EditEngine.Apply(repeated, [new EditStep("value=1;", "x")]);
        EditOutcome none = EditEngine.Apply(repeated, [new EditStep("something else entirely", "x")]);
        EditOutcome blank = EditEngine.Apply(repeated, [new EditStep(" \n \t", "x")]);

        Assert.Equal([1, 2, 3], many.Candidates.Select(static candidate => candidate.Line));
        Assert.All(many.Candidates, static candidate => Assert.Equal("  value = 1;", candidate.Text));
        Assert.Empty(none.Candidates);
        Assert.Empty(blank.Candidates);
        Assert.Equal(ErrorCodes.EditNoMatch.Value, blank.Failure!.Code);
    }

    [Fact]
    public void Edits_that_leave_the_file_as_it_is_are_refused()
    {
        EditOutcome outcome = EditEngine.Apply(Source, [new EditStep("a + b", "a - b"), new EditStep("return a - b;\n}\n\n", "return a + b;\n}\n\n")]);

        Assert.Equal((ErrorCodes.EditNoChange.Value, -1, Source), (outcome.Failure!.Code, outcome.FailedEdit, outcome.Text));
    }

    [Fact]
    public void A_file_with_windows_line_endings_is_matched_with_line_feeds_and_keeps_its_endings()
    {
        string windows = Source.Replace("\n", "\r\n", StringComparison.Ordinal);

        EditOutcome fromLineFeeds = EditEngine.Apply(windows, [new EditStep("{\n    return a + b;\n}", "{\n    var sum = a + b;\n    return sum;\n}")]);
        EditOutcome fromWindows = EditEngine.Apply(windows, [new EditStep("{\r\n    return a + b;\r\n}", "{\r\n    var sum = a + b;\r\n    return sum;\r\n}")]);

        Assert.Null(fromLineFeeds.Failure);
        Assert.Equal(fromLineFeeds.Text, fromWindows.Text);
        Assert.Contains("{\r\n    var sum = a + b;\r\n    return sum;\r\n}", fromLineFeeds.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", fromLineFeeds.Text.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_mixes_line_endings_keeps_them_line_by_line()
    {
        // Audit T7: the model sees lines without endings, so it writes \n; every line keeps the ending it had.
        const string Mixed = "a\r\nb\nc\r\n";

        EditOutcome withLineFeeds = EditEngine.Apply(Mixed, [new EditStep("a\nb\n", "A\nB\n")]);
        EditOutcome asInTheFile = EditEngine.Apply(Mixed, [new EditStep("a\r\nb\n", "A\r\nB\n")]);
        EditOutcome fewer = EditEngine.Apply(Mixed, [new EditStep("a\nb\n", "X\n")]);
        EditOutcome inside = EditEngine.Apply(Mixed, [new EditStep("b", "b1\nb2")]);
        EditOutcome missing = EditEngine.Apply(Mixed, [new EditStep("a\n  b\n", "x")]);

        Assert.Equal("A\r\nB\nc\r\n", withLineFeeds.Text);
        Assert.Equal(withLineFeeds.Text, asInTheFile.Text);
        Assert.Equal("X\r\nc\r\n", fewer.Text);
        Assert.Equal("a\r\nb1\nb2\nc\r\n", inside.Text);
        Assert.Equal(ErrorCodes.EditNoMatch.Value, missing.Failure!.Code);
        Assert.Equal(new EditCandidate(1, "a\nb"), Assert.Single(missing.Candidates));
    }

    [Fact]
    public void Line_breaks_in_new_text_take_the_files_endings_not_their_own()
    {
        EditOutcome unix = EditEngine.Apply("a\nb\n", [new EditStep("a\n", "x\r\ny\r\n")]);
        EditOutcome windows = EditEngine.Apply("a\r\nb\r\n", [new EditStep("a", "x\ny")]);
        EditOutcome none = EditEngine.Apply("ab", [new EditStep("a", "x\r\ny")]);

        Assert.Equal("x\ny\nb\n", unix.Text);
        Assert.Equal("x\r\ny\r\nb\r\n", windows.Text);
        Assert.Equal("x\r\nyb", none.Text);
    }

    [Fact]
    public void Every_occurrence_of_a_replace_all_keeps_its_own_lines_endings()
    {
        EditOutcome outcome = EditEngine.Apply("k\r\nx\nk\nx\r\n", [new EditStep("k\nx", "k2\nx2", ReplaceAll: true)]);

        Assert.Equal(("k2\r\nx2\nk2\nx2\r\n", 2), (outcome.Text, outcome.Replacements));
    }

    /// <summary>The sprint of 2026-12-11: edit 0 was valid, edit 1 was not, and the refusal named neither.</summary>
    [Fact]
    public void A_refused_call_says_of_each_edit_whether_it_would_apply_and_changes_nothing()
    {
        EditOutcome outcome = EditEngine.Apply(Source, [new EditStep("return a + b;", "return b + a;"), new EditStep("return a * b;", "x"), new EditStep("(int a, int b)", "()")]);

        Assert.Equal((ErrorCodes.EditNoMatch.Value, 1, Source), (outcome.Failure!.Code, outcome.FailedEdit, outcome.Text));
        Assert.Equal(3, outcome.Checks.Count);
        Assert.Equal(new EditCheck(0, 3), outcome.Checks[0]);
        Assert.Equal((1, "the old text does not occur in the file"), (outcome.Checks[1].Edit, outcome.Checks[1].Problem));
        Assert.Equal((2, 1), (outcome.Checks[2].Edit, outcome.Checks[2].Line));
        Assert.StartsWith("the old text occurs 2 times (from lines 1, 6)", outcome.Checks[2].Problem, StringComparison.Ordinal);
    }

    /// <summary>The sprint's first "does not occur": one word of the first line differed, and the model read the file to find it.</summary>
    [Fact]
    public void An_old_text_that_does_not_occur_is_shown_the_nearest_lines_numbered_and_the_word_that_differs()
    {
        const string File = "import test from 'node:test';\n\ntest('9.3 rows', () => {\n  ok();\n});\n\ntest('9.4 total row cell widens the column', () => {\n  const c = [];\n  check(c);\n});\n";

        EditOutcome outcome = EditEngine.Apply(File, [new EditStep("test('9.4 total row widens the column', () => {\n  const c = [];\n  check(c);\n});", "x")]);

        EditCheck check = Assert.Single(outcome.Checks);
        Assert.Equal(7, check.Line);
        Assert.Equal("     7\ttest('9.4 total row cell widens the column', () => {\n     8\t  const c = [];\n     9\t  check(c);\n    10\t});\n", check.Nearest);
        Assert.Equal("line 7: the file has `cell` there, which the old text leaves out", check.Differs);
    }

    [Theory]
    [InlineData("    value = 1;\n    next\n", "  value = 1;\n  next", "indentation: line 1 of the file starts with 4 spaces, the old text with 2 spaces")]
    [InlineData("\tvalue = 1;\n", "    value = 1;", "indentation: line 1 of the file starts with 1 tab, the old text with 4 spaces")]
    [InlineData("value = 1; \nnext\n", "value = 1;\nnext", "line 1 of the file ends with whitespace (1 space) that the old text leaves out")]
    [InlineData("say(‘hi’);\n", "say('hi');", "line 1: the file has `‘hi’` (U+2018, U+2019) where the old text has `'hi'`")]
    [InlineData("say(\"hi there\");\n", "say(\"hi there\");", "spacing inside line 1: the file has U+00A0 where the old text has a plain space or tab")]
    [InlineData("const total = sum(a, b);\n", "const total = add(a, b);", "line 1: the file has `sum` where the old text has `add`")]
    [InlineData("a\nb\n", "a\nb\nc", "the old text goes on past the end of the file, which has 2 lines")]
    public void What_differs_is_said_in_a_few_words(string file, string oldText, string differs)
    {
        EditOutcome outcome = EditEngine.Apply(file, [new EditStep(oldText, "x")]);

        Assert.Equal(ErrorCodes.EditNoMatch.Value, outcome.Failure!.Code);
        Assert.Equal(differs, Assert.Single(outcome.Checks).Differs);
    }

    [Fact]
    public void The_nearest_lines_are_bounded_and_none_are_shown_when_nothing_resembles_the_old_text()
    {
        string file = string.Concat(Enumerable.Range(1, 40).Select(static n => $"line number {n} {new string('x', n == 25 ? 500 : 3)}\n"));
        string longOld = string.Concat(Enumerable.Range(20, 30).Select(static n => $"line number {n} yyy\n"));

        EditCheck bounded = Assert.Single(EditEngine.Apply(file, [new EditStep(longOld, "x")]).Checks);
        EditCheck nothing = Assert.Single(EditEngine.Apply(file, [new EditStep("completely unrelated text here", "x")]).Checks);

        Assert.Equal(EditNearest.MaxLines, bounded.Nearest!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(20, bounded.Line);
        Assert.Contains(" … [line cut]\n", bounded.Nearest, StringComparison.Ordinal);
        Assert.True(bounded.Nearest.Length < 12 * (EditNearest.MaxLineChars + 30));
        Assert.Equal((0, null, null), (nothing.Line, nothing.Nearest, nothing.Differs));
    }

    [Fact]
    public void A_repeated_first_line_finds_the_place_whose_next_lines_resemble_the_old_text_most()
    {
        const string File = "}\nfoo();\n}\nbar(1);\n";

        EditCheck check = Assert.Single(EditEngine.Apply(File, [new EditStep("}\nbar(2);", "x")]).Checks);

        Assert.Equal(3, check.Line);
        Assert.Equal("line 4: the file has `1` where the old text has `2`", check.Differs);
    }

    /// <summary>Read shows lines without their endings, so the model cannot see that the last line has no line break after it.</summary>
    [Fact]
    public void An_old_text_ending_with_a_line_break_matches_the_last_line_of_a_file_without_one()
    {
        EditOutcome unix = EditEngine.Apply("a\nb", [new EditStep("b\n", "c\n")]);
        EditOutcome windows = EditEngine.Apply("a\r\nb", [new EditStep("a\nb\n", "x\ny\n")]);
        EditOutcome twice = EditEngine.Apply("abab", [new EditStep("ab\n", "c\n")]);

        Assert.Equal("a\nc", unix.Text);
        Assert.Equal("x\r\ny", windows.Text);
        Assert.Equal(("abab", ErrorCodes.EditNoMatch.Value), (twice.Text, twice.Failure!.Code));
    }

    [Fact]
    public void A_lone_carriage_return_is_not_a_windows_line_ending()
    {
        EditOutcome outcome = EditEngine.Apply("a\rb\r\nc", [new EditStep("b\r\nc", "x")]);

        Assert.Equal("a\rx", outcome.Text);
    }
}
