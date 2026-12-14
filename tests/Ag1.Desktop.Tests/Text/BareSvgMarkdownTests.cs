using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// An SVG drawing a model writes outside a code fence: it reads as one code block in the language svg, from its
/// <c>&lt;svg</c> line to the line holding <c>&lt;/svg&gt;</c>, and while it is still arriving it streams as an open fence does.
/// </summary>
public sealed class BareSvgMarkdownTests
{
    private const string Drawing = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\">\n  <circle cx=\"5\" cy=\"5\" r=\"4\"/>\n</svg>";

    [Fact]
    public void A_bare_drawing_becomes_one_code_block_in_svg_with_its_exact_text()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse(Drawing);

        MarkdownBlock block = Assert.Single(blocks);
        Assert.Equal((MarkdownBlockKind.Code, "svg", Drawing), (block.Kind, block.Language, block.Code));
    }

    [Fact]
    public void Text_before_and_after_a_bare_drawing_stays_paragraphs_even_without_blank_lines()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("Here is the drawing:\n" + Drawing + "\nIt shows a circle.\n\nThat is all.");

        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Code, MarkdownBlockKind.Paragraph, MarkdownBlockKind.Paragraph], blocks.Select(static block => block.Kind));
        Assert.Equal("Here is the drawing:", blocks[0].PlainText);
        Assert.Equal(Drawing, blocks[1].Code);
        Assert.Equal(("It shows a circle.", "That is all."), (blocks[2].PlainText, blocks[3].PlainText));
    }

    [Theory]
    [InlineData("<svg/>")]
    [InlineData("<SVG width=\"1\" height=\"1\" />")]
    [InlineData("  <svg><rect width=\"1\" height=\"1\"/></svg>")]
    public void A_drawing_whole_on_its_first_line_closes_on_that_line(string line)
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse(line + "\nAfter it.");

        Assert.Equal([MarkdownBlockKind.Code, MarkdownBlockKind.Paragraph], blocks.Select(static block => block.Kind));
        Assert.Equal(line.TrimStart(), blocks[0].Code);
        Assert.Equal("After it.", blocks[1].PlainText);
    }

    [Theory]
    [InlineData("<svgs are vector drawings")]
    [InlineData("    <svg width=\"1\">")]
    [InlineData("The <svg> element")]
    public void A_line_that_only_mentions_svg_or_is_indented_four_columns_stays_a_paragraph(string line)
    {
        MarkdownBlock block = Assert.Single(MarkdownParser.Parse(line));

        Assert.Equal(MarkdownBlockKind.Paragraph, block.Kind);
    }

    [Fact]
    public void An_unclosed_drawing_streams_as_an_open_code_block_and_closes_on_its_end_tag()
    {
        var document = new MarkdownDocument();
        string text = "Look:\n\n" + Drawing + "\nDone.";

        for (int at = 0; at < text.Length; at += 3)
        {
            document.Append(text.Substring(at, Math.Min(3, text.Length - at)));
            Assert.Equal(MarkdownParser.Parse(document.ToString()), document.Blocks);
        }

        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Code, MarkdownBlockKind.Paragraph], document.Blocks.Select(static block => block.Kind));
        Assert.Equal(Drawing, document.Blocks[1].Code);
    }

    [Fact]
    public void A_drawing_still_arriving_is_code_up_to_its_last_line()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("<svg width=\"4\" height=\"4\">\n  <rect width=\"4\"");

        MarkdownBlock block = Assert.Single(blocks);
        Assert.Equal((MarkdownBlockKind.Code, "svg", "<svg width=\"4\" height=\"4\">\n  <rect width=\"4\""), (block.Kind, block.Language, block.Code));
    }

    [Fact]
    public void A_fenced_drawing_is_read_as_before()
    {
        MarkdownBlock block = Assert.Single(MarkdownParser.Parse("```svg\n" + Drawing + "\n```"));

        Assert.Equal((MarkdownBlockKind.Code, "svg", Drawing), (block.Kind, block.Language, block.Code));
    }
}
