using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// The Markdown a model writes, read into blocks and styled runs (plan revision 73, C15; v11 stage B). The cases include the
/// answer Qwen 3.6 35B-A3B gave in the live sweep of 2026-11-22, which showed its Markdown as raw characters.
/// </summary>
public sealed class MarkdownTests
{
    [Fact]
    public void The_sweeps_answer_reads_as_a_paragraph_bullets_with_strong_text_and_a_closing_paragraph()
    {
        const string Answer = "This workspace has two files. I can help you:\n\n- **Edit and create files** — read and write content\n- **Run commands** — execute PowerShell\n\nWhat would you like to work on?";

        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse(Answer);

        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Bullet, MarkdownBlockKind.Bullet, MarkdownBlockKind.Paragraph], blocks.Select(static block => block.Kind));
        Assert.Equal([new MarkdownRun("Edit and create files", Bold: true), new MarkdownRun(" — read and write content")], blocks[1].Runs);
        Assert.Equal("Run commands — execute PowerShell", blocks[2].PlainText);
        Assert.Equal("What would you like to work on?", blocks[3].PlainText);
    }

    [Fact]
    public void A_paragraph_keeps_the_models_line_breaks_and_a_blank_line_starts_another()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("one\ntwo\r\n\r\nthree");

        Assert.Equal(["one\ntwo", "three"], blocks.Select(static block => block.PlainText), StringComparer.Ordinal);
    }

    [Fact]
    public void Headings_lists_quotes_and_rules_are_their_own_blocks()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("# Title\n### Small\n#tag\n- a\n  - nested\n3. third\n10) tenth\n> said\n> more\n---\n2 * 3 = 6");

        Assert.Equal(
            [MarkdownBlockKind.Heading, MarkdownBlockKind.Heading, MarkdownBlockKind.Paragraph, MarkdownBlockKind.Bullet, MarkdownBlockKind.Bullet, MarkdownBlockKind.Numbered, MarkdownBlockKind.Numbered, MarkdownBlockKind.Paragraph, MarkdownBlockKind.Rule, MarkdownBlockKind.Paragraph],
            blocks.Select(static block => block.Kind));
        Assert.Equal((1, 3), (blocks[0].Level, blocks[1].Level));
        Assert.Equal("#tag", blocks[2].PlainText);
        Assert.Equal((0, 1), (blocks[3].Depth, blocks[4].Depth));
        Assert.Equal((3, 10, 0), (blocks[5].Number, blocks[6].Number, blocks[5].Depth));
        Assert.Equal(("said\nmore", 1), (blocks[7].PlainText, blocks[7].Quote));
        Assert.Equal(0, blocks[9].Quote);
        Assert.Equal("2 * 3 = 6", blocks[9].PlainText);
    }

    [Fact]
    public void Nested_lists_tasks_and_an_items_later_paragraphs_and_code_keep_their_depth()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("1. First\n   - [x] done\n   - [ ] open\n\n   More about the first.\n\n   ```bash\n   ls\n   ```\n2. Second\nand its lazy line");

        Assert.Equal(
            [MarkdownBlockKind.Numbered, MarkdownBlockKind.Bullet, MarkdownBlockKind.Bullet, MarkdownBlockKind.Paragraph, MarkdownBlockKind.Code, MarkdownBlockKind.Numbered],
            blocks.Select(static block => block.Kind));
        Assert.Equal([0, 1, 1, 1, 1, 0], blocks.Select(static block => block.Depth));
        Assert.Equal([null, true, false, null, null, null], blocks.Select(static block => block.Checked));
        Assert.Equal(("done", "open"), (blocks[1].PlainText, blocks[2].PlainText));
        Assert.Equal(("ls", "bash"), (blocks[4].Code, blocks[4].Language));
        Assert.Equal(("Second\nand its lazy line", 2), (blocks[5].PlainText, blocks[5].Number));
    }

    [Fact]
    public void A_numbered_line_inside_prose_does_not_start_a_list_unless_it_is_the_first()
    {
        Assert.Equal([MarkdownBlockKind.Paragraph], MarkdownParser.Parse("The release came out in\n1990. It sold well.").Select(static block => block.Kind));
        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Numbered], MarkdownParser.Parse("Steps:\n1. Do it").Select(static block => block.Kind));
    }

    [Fact]
    public void Fenced_code_is_kept_exactly_with_its_language_and_an_unclosed_fence_runs_to_the_end()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("Run:\n```powershell\nGet-ChildItem  -File\n  **not bold**\n> not quoted\n```\nAfter.\n~~~\nopen");

        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Code, MarkdownBlockKind.Paragraph, MarkdownBlockKind.Code], blocks.Select(static block => block.Kind));
        Assert.Equal(("Get-ChildItem  -File\n  **not bold**\n> not quoted", "powershell"), (blocks[1].Code, blocks[1].Language));
        Assert.Equal(("open", ""), (blocks[3].Code, blocks[3].Language));
    }

    [Fact]
    public void A_table_is_a_real_table_with_its_alignments_and_cells_and_ends_at_a_line_without_a_pipe()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("Files:\n| File | Lines | Kind |\n|:---|--:|:-:|\n| `a.md` | 12 | **text** |\n| b\\|c | 3 |\nDone.");

        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Table, MarkdownBlockKind.Paragraph], blocks.Select(static block => block.Kind));
        MarkdownTable table = blocks[1].Table!;
        Assert.Equal([MarkdownAlignment.Left, MarkdownAlignment.Right, MarkdownAlignment.Center], table.Alignments);
        Assert.Equal(["File", "Lines", "Kind"], table.Header.Select(static cell => MarkdownBlock.Plain(cell)), StringComparer.Ordinal);
        Assert.Equal([new MarkdownRun("a.md", Code: true)], table.Rows[0][0]);
        Assert.Equal([new MarkdownRun("text", Bold: true)], table.Rows[0][2]);
        Assert.Equal(["b|c", "3", ""], table.Rows[1].Select(static cell => MarkdownBlock.Plain(cell)), StringComparer.Ordinal);
        Assert.Equal("Done.", blocks[2].PlainText);
    }

    [Fact]
    public void Inline_styles_nest_and_code_links_and_strikes_keep_their_text()
    {
        Assert.Equal(
            [new MarkdownRun("a ", Bold: true), new MarkdownRun("b", Bold: true, Italic: true), new MarkdownRun(" c", Bold: true)],
            MarkdownInlines.Parse("**a *b* c**"));
        Assert.Equal([new MarkdownRun("x "), new MarkdownRun("y", Italic: true), new MarkdownRun(" z")], MarkdownInlines.Parse("x _y_ z"));
        Assert.Equal([new MarkdownRun("strong", Bold: true)], MarkdownInlines.Parse("__strong__"));
        Assert.Equal([new MarkdownRun("ab", Bold: true)], MarkdownInlines.Parse("**a**__b__"));
        Assert.Equal([new MarkdownRun("run "), new MarkdownRun("a*b*c", Code: true)], MarkdownInlines.Parse("run `a*b*c`"));
        Assert.Equal([new MarkdownRun("old", Strike: true), new MarkdownRun(" new")], MarkdownInlines.Parse("~~old~~ new"));
        Assert.Equal([new MarkdownRun("see "), new MarkdownRun("docs", Target: "https://example.org/d")], MarkdownInlines.Parse("see [docs](https://example.org/d)"));
        Assert.Equal([new MarkdownRun("see "), new MarkdownRun("the ", Target: "https://e.org/a_(b)"), new MarkdownRun("docs", Bold: true, Target: "https://e.org/a_(b)")], MarkdownInlines.Parse("see [the **docs**](https://e.org/a_(b) \"Title\")"));
        Assert.Equal("see docs", new MarkdownBlock(MarkdownBlockKind.Paragraph, MarkdownInlines.Parse("see [docs](https://example.org/d)")).PlainText);
    }

    [Fact]
    public void Addresses_in_the_text_are_links_without_their_trailing_punctuation_and_escapes_are_text()
    {
        Assert.Equal(
            [new MarkdownRun("Read "), new MarkdownRun("https://e.org/a?b=1", Target: "https://e.org/a?b=1"), new MarkdownRun(".")],
            MarkdownInlines.Parse("Read https://e.org/a?b=1."));
        Assert.Equal([new MarkdownRun("(see "), new MarkdownRun("www.e.org", Target: "https://www.e.org"), new MarkdownRun(")")], MarkdownInlines.Parse("(see www.e.org)"));
        Assert.Equal([new MarkdownRun("https://e.org/x", Target: "https://e.org/x")], MarkdownInlines.Parse("<https://e.org/x>"));
        Assert.Equal([new MarkdownRun("me@e.org", Target: "mailto:me@e.org")], MarkdownInlines.Parse("<me@e.org>"));
        Assert.Equal([new MarkdownRun("*not* [x](y) `z`")], MarkdownInlines.Parse("\\*not\\* \\[x\\](y) \\`z\\`"));
        Assert.Equal([new MarkdownRun("<b>html</b> stays text")], MarkdownInlines.Parse("<b>html</b> stays text"));
    }

    [Theory]
    [InlineData("snake_case_name")]
    [InlineData("2 * 3 * 4")]
    [InlineData("**open")]
    [InlineData("`open")]
    [InlineData("[text](open")]
    [InlineData("a * b*")]
    [InlineData("*a *b")]
    [InlineData("~~~three~~~")]
    [InlineData("[a]")]
    public void A_marker_without_its_partner_is_text_as_written(string text) =>
        Assert.Equal([new MarkdownRun(text)], MarkdownInlines.Parse(text));
}
