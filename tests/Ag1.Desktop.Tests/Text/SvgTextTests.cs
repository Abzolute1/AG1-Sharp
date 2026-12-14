using System.Text;
using System.Xml.Linq;
using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// A drawing's text is read as plain data to be laid over its picture (images of 2026-12-04, D-P8-82): each run with its characters,
/// position, font and colour as SVG inherits them, every transform around it multiplied in; text that cannot be placed as a browser
/// places it is left out and said to be; the saved file holds the text again, written from what was read.
/// </summary>
public sealed class SvgTextTests
{
    private const string Ns = "xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\"";
    private const string Box = "<rect width=\"10\" height=\"10\"/>";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    [Fact]
    public void A_label_is_read_with_its_position_size_weight_family_and_colour()
    {
        SvgText text = Single($"<text x=\"10\" y=\"20\" font-size=\"14\" font-weight=\"bold\" font-style=\"italic\" font-family=\"Arial, sans-serif\" fill=\"#336699\">Sales</text>");

        SvgTextChunk chunk = Assert.Single(text.Chunks);
        Assert.Equal((10d, 20d, SvgTextAnchor.Start), (chunk.X, chunk.Y, chunk.Anchor));
        Assert.Equal(new SvgTextRun("Sales", 0, 0, 14, 700, true, SvgFontKind.Sans, 0xFF336699, SvgTextBaseline.Alphabetic), Assert.Single(chunk.Runs));
        Assert.Equal(SvgMatrix.Identity, text.Transform);
    }

    [Fact]
    public void A_text_with_no_position_or_style_starts_at_the_origin_in_black_at_sixteen_units()
    {
        SvgTextChunk chunk = Assert.Single(Single("<text>Plain</text>").Chunks);

        Assert.Equal((0d, 0d), (chunk.X, chunk.Y));
        Assert.Equal(new SvgTextRun("Plain", 0, 0, 16, 400, false, SvgFontKind.Sans, SvgColor.Black, SvgTextBaseline.Alphabetic), Assert.Single(chunk.Runs));
    }

    [Fact]
    public void White_space_is_collapsed_across_the_whole_text_as_SVG_collapses_it()
    {
        SvgText text = Single("<text>\n    Total:\t <tspan font-weight=\"bold\">  42 </tspan>\n  <tspan> units </tspan>\n</text>");

        Assert.Equal(["Total: ", "42 ", "units"], text.Runs.Select(static run => run.Text), StringComparer.Ordinal);
        Assert.Equal(["a  b  c "], Single("<text xml:space=\"preserve\">a  b  c\t</text>").Runs.Select(static run => run.Text), StringComparer.Ordinal);
    }

    [Fact]
    public void A_tspan_without_x_or_y_goes_on_and_one_with_x_or_y_starts_a_new_line()
    {
        SvgText text = Single("<text x=\"5\" y=\"10\" font-size=\"10\" text-anchor=\"middle\">A<tspan dx=\"2\">B</tspan><tspan x=\"5\" dy=\"1.2em\">C</tspan><tspan y=\"40\" text-anchor=\"end\">D</tspan></text>");

        Assert.Equal(3, text.Chunks.Count);
        Assert.Equal((5d, 10d, SvgTextAnchor.Middle), (text.Chunks[0].X, text.Chunks[0].Y, text.Chunks[0].Anchor));
        Assert.Equal([("A", 0d, 0d), ("B", 2d, 0d)], text.Chunks[0].Runs.Select(static run => (run.Text, run.Dx, run.Dy)));
        Assert.Equal((5d, (double?)null), (text.Chunks[1].X, text.Chunks[1].Y));
        Assert.Equal(12, Assert.Single(text.Chunks[1].Runs).Dy, 9);
        Assert.Equal(((double?)null, 40d, SvgTextAnchor.End), (text.Chunks[2].X, text.Chunks[2].Y, text.Chunks[2].Anchor));
    }

    [Fact]
    public void A_position_on_a_tspan_whose_first_space_collapses_moves_its_first_drawn_character()
    {
        SvgText text = Single("<text x=\"1\" y=\"2\">A <tspan x=\"30\" dy=\"4\"> B</tspan></text>");

        Assert.Equal([("A ", 1d, 2d), ("B", 30d, (double?)null)], text.Chunks.Select(static chunk => (chunk.Runs[0].Text, chunk.X!.Value, chunk.Y)));
        Assert.Equal(4, text.Chunks[1].Runs[0].Dy);
    }

    [Fact]
    public void Fill_and_font_size_are_inherited_from_groups_and_every_opacity_multiplies()
    {
        SvgTextRun run = Assert.Single(Single("<g fill=\"red\" font-size=\"20\" font-family=\"Georgia\" opacity=\"0.5\"><g fill-opacity=\"0.5\"><text font-size=\"50%\">x</text></g></g>").Runs);

        Assert.Equal((0x40FF0000u, 10d, SvgFontKind.Serif), (run.Color, run.FontSize, run.Font));
    }

    [Theory]
    [InlineData("<g color=\"#00ff00\"><text fill=\"currentColor\">x</text></g>", 0xFF00FF00u)]
    [InlineData("<text fill=\"currentColor\" color=\"blue\">x</text>", 0xFF0000FFu)]
    [InlineData("<text fill=\"none\" stroke=\"blue\">x</text>", 0xFF0000FFu)]
    [InlineData("<g fill=\"red\"><text fill=\"inherit\">x</text></g>", 0xFFFF0000u)]
    [InlineData("<g fill=\"red\"><text fill=\"not a colour\">x</text></g>", 0xFFFF0000u)]
    [InlineData("<text fill=\"rgba(0, 0, 255, 0.5)\">x</text>", 0x800000FFu)]
    [InlineData("<defs><linearGradient id=\"g\"><stop offset=\"0\" stop-color=\"#123456\"/><stop offset=\"1\" stop-color=\"white\"/></linearGradient></defs><text fill=\"url(#g)\">x</text>", 0xFF123456u)]
    [InlineData("<defs><linearGradient id=\"a\"><stop stop-color=\"#abcdef\" stop-opacity=\"0.5\"/></linearGradient><radialGradient id=\"b\" href=\"#a\"/></defs><text fill=\"url(#b)\">x</text>", 0x80ABCDEFu)]
    [InlineData("<text fill=\"url(#missing) #00ff00\">x</text>", 0xFF00FF00u)]
    [InlineData("<g visibility=\"hidden\"><text>x</text></g>", 0u)]
    public void The_colour_of_text_follows_SVGs_paint_rules(string body, uint color) =>
        Assert.Equal(color, Assert.Single(Single(body).Runs).Color);

    [Fact]
    public void Nested_transforms_are_multiplied_inside_out()
    {
        SvgText text = Single("<g transform=\"translate(10,20)\"><g transform=\"scale(2)\"><text transform=\"rotate(90)\">x</text></g></g>");

        AssertNear((10, 22), text.Transform.Apply(1, 0));
        AssertNear((8, 20), text.Transform.Apply(0, 1));
    }

    [Fact]
    public void A_nested_svg_maps_its_view_box_into_its_viewport_and_percentages_are_of_it()
    {
        SvgText text = Single("<svg x=\"100\" y=\"50\" width=\"200\" height=\"100\" viewBox=\"0 0 20 10\"><text x=\"50%\" y=\"100%\">x</text></svg>");

        AssertNear((110, 60), text.Transform.Apply(1, 1));
        Assert.Equal((10d, 10d), (text.Chunks[0].X, text.Chunks[0].Y));
    }

    [Theory]
    [InlineData(null, 1, 50, 0)]
    [InlineData("xMinYMin meet", 1, 0, 0)]
    [InlineData("xMaxYMax", 1, 100, 0)]
    [InlineData("xMidYMid slice", 2, 0, -50)]
    public void The_view_maps_the_view_box_into_the_shown_box_as_preserveAspectRatio_says(string? aspect, double scale, double x, double y)
    {
        string attribute = aspect is null ? string.Empty : $" preserveAspectRatio=\"{aspect}\"";

        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns} width=\"200\" height=\"100\" viewBox=\"0 0 100 100\"{attribute}>{Box}</svg>");

        Assert.Equal(new SvgMatrix(scale, 0, 0, scale, x, y), drawing.View);
    }

    [Fact]
    public void A_view_box_that_is_not_kept_square_stretches_and_a_huge_one_is_scaled_into_the_box()
    {
        Assert.Equal(new SvgMatrix(2, 0, 0, 1, 0, 0), SvgCleaner.Clean($"<svg {Ns} width=\"200\" height=\"100\" viewBox=\"0 0 100 100\" preserveAspectRatio=\"none\">{Box}</svg>").View);
        SvgMatrix huge = SvgCleaner.Clean($"<svg {Ns} width=\"2000\" height=\"1000\" viewBox=\"-5 0 2000 1000\">{Box}</svg>").View;
        AssertNear((1.6, 0), huge.Apply(0, 0));
        AssertNear((641.6, 320), huge.Apply(2000, 1000));
    }

    [Theory]
    [InlineData("<text><textPath href=\"#p\">along</textPath></text>")]
    [InlineData("<text x=\"1 2 3\">abc</text>")]
    [InlineData("<text><tspan dy=\"0 4\">ab</tspan></text>")]
    [InlineData("<text rotate=\"45\">abc</text>")]
    [InlineData("<text writing-mode=\"tb\">abc</text>")]
    [InlineData("<g style=\"writing-mode: vertical-rl\"><text>abc</text></g>")]
    [InlineData("<defs><pattern id=\"p\" width=\"1\" height=\"1\"/></defs><text fill=\"url(#p)\">abc</text>")]
    [InlineData("<a href=\"#x\"><text>linked</text></a>")]
    [InlineData("<switch><text>one of these</text></switch>")]
    [InlineData("<foreignObject width=\"10\" height=\"10\"><div xmlns=\"http://www.w3.org/1999/xhtml\">html</div></foreignObject>")]
    [InlineData("<defs><text id=\"t\">again</text></defs><use href=\"#t\"/>")]
    [InlineData("<defs><g id=\"t\"><text>again</text></g></defs><use xlink:href=\"#t\"/>")]
    public void Text_that_cannot_be_placed_is_left_out_and_said_to_be(string body)
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns}>{body}<text>kept</text>{Box}</svg>");

        Assert.True(drawing.DroppedText);
        Assert.Equal("kept", drawing.Words);
        Assert.Equal("Some text in this drawing could not be placed, so it is left out.", SvgCleaner.TextLeftOut);
    }

    [Fact]
    public void Text_that_is_not_drawn_in_a_browser_either_is_not_said_to_be_left_out()
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns}><defs><text id=\"t\">unused</text></defs><clipPath id=\"c\"><text>clip</text></clipPath><text display=\"none\">gone</text><g display=\"none\"><text>gone</text></g><text visibility=\"hidden\">hidden</text><text rotate=\"0 0\">turned</text><text> </text>{Box}</svg>");

        Assert.False(drawing.DroppedText);
        Assert.Equal(["hidden", "turned"], drawing.Texts.SelectMany(static text => text.Runs).Select(static run => run.Text), StringComparer.Ordinal);
        Assert.Equal("turned", drawing.Words);
    }

    [Fact]
    public void A_drawing_of_text_alone_is_drawn()
    {
        SvgDrawing drawing = SvgCleaner.Clean("<svg xmlns=\"http://www.w3.org/2000/svg\"><text y=\"20\">Only words</text></svg>");

        Assert.Null(drawing.Problem);
        Assert.Equal("Only words", drawing.Words);
    }

    [Fact]
    public void More_runs_or_characters_than_the_caps_is_too_large_and_the_caps_themselves_are_drawn()
    {
        static string Runs(int count) => $"<svg {Ns}><text>{string.Concat(Enumerable.Repeat("<tspan dx=\"1\">a</tspan>", count))}</text></svg>";
        static string Characters(int count) => $"<svg {Ns}><text>{new string('a', count)}</text></svg>";

        Assert.Equal(SvgCleaner.TooLarge, SvgCleaner.Clean(Runs(SvgCleaner.MaxTextRuns + 1)).Problem);
        Assert.Equal(SvgCleaner.MaxTextRuns, SvgCleaner.Clean(Runs(SvgCleaner.MaxTextRuns)).Texts.Single().Runs.Count());
        Assert.Equal(SvgCleaner.TooLarge, SvgCleaner.Clean(Characters(SvgCleaner.MaxTextCharacters + 1)).Problem);
        Assert.Null(SvgCleaner.Clean(Characters(SvgCleaner.MaxTextCharacters)).Problem);
    }

    [Fact]
    public void Text_is_plain_characters_and_never_markup_or_a_link()
    {
        const string Source = "<svg xmlns=\"http://www.w3.org/2000/svg\"><text onclick=\"alert(1)\">&lt;script&gt;alert(1)&lt;/script&gt;<![CDATA[<a href=\"https://e.org\">x</a>]]>&#x202E;&#x85;</text></svg>";

        SvgDrawing drawing = SvgCleaner.Clean(Source);

        const string Expected = "<script>alert(1)</script><a href=\"https://e.org\">x</a>‮";
        Assert.Equal(Expected, drawing.Words);
        Assert.DoesNotContain("e.org", Encoding.UTF8.GetString(drawing.Svg!.Value.Span), StringComparison.Ordinal);
        XElement file = File(drawing);
        // Text split by entities and a CDATA section goes on in one style, so it is one run.
        Assert.Equal(["svg", "text", "tspan"], file.DescendantsAndSelf().Select(static e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal(Expected, file.Element(Svg + "text")!.Value);
        Assert.DoesNotContain(file.DescendantsAndSelf().Attributes(), static a => a.Name.LocalName is "onclick" or "href");
    }

    [Fact]
    public void The_saved_file_holds_the_text_as_svg_text_written_from_what_was_read()
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns} width=\"100\" height=\"50\"><g transform=\"translate(5 5)\"><text x=\"10\" y=\"20\" class=\"c\" font-family=\"url(https://e.org/f.woff), Comic Sans MS\" style=\"fill:red; font-size: 12px\" text-anchor=\"middle\" dominant-baseline=\"central\">Hi<tspan font-weight=\"bold\" fill-opacity=\"0.5\">!</tspan></text></g>{Box}</svg>");

        XElement text = File(drawing).Element(Svg + "text")!;
        Assert.Equal(SvgMatrix.Translate(5, 5).ToString(), (string?)text.Attribute("transform"));
        XElement[] spans = [.. text.Elements(Svg + "tspan")];
        Assert.Equal(
            ["x=10 y=20 font-size=12 font-family='Segoe UI Variable Text', 'Segoe UI', sans-serif fill=#ff0000 text-anchor=middle dominant-baseline=central", "font-size=12 font-family='Segoe UI Variable Text', 'Segoe UI', sans-serif font-weight=700 fill=#ff0000 fill-opacity=0.502 text-anchor=middle dominant-baseline=central"],
            spans.Select(static span => string.Join(' ', span.Attributes().Select(static a => a.Name.LocalName + "=" + a.Value))),
            StringComparer.Ordinal);
        Assert.Equal(["Hi", "!"], spans.Select(static span => span.Value), StringComparer.Ordinal);
        Assert.DoesNotContain("e.org", File(drawing).ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("serif", SvgFontKind.Serif)]
    [InlineData("'Times New Roman', Times, serif", SvgFontKind.Serif)]
    [InlineData("monospace", SvgFontKind.Mono)]
    [InlineData("\"Courier New\", monospace", SvgFontKind.Mono)]
    [InlineData("Fira Code", SvgFontKind.Mono)]
    [InlineData("sans-serif", SvgFontKind.Sans)]
    [InlineData("Helvetica Neue, Arial", SvgFontKind.Sans)]
    [InlineData("Unknown Face, Georgia", SvgFontKind.Serif)]
    [InlineData("Wingdings", SvgFontKind.Sans)]
    [InlineData("url(https://e.org/f.woff)", SvgFontKind.Sans)]
    public void A_font_family_is_read_only_as_one_of_three_installed_kinds(string family, SvgFontKind kind) =>
        Assert.Equal(kind, Assert.Single(Single($"<text font-family=\"{family.Replace("\"", "&quot;", StringComparison.Ordinal)}\">x</text>").Runs).Font);

    [Theory]
    [InlineData("dominant-baseline=\"middle\"", SvgTextBaseline.Middle)]
    [InlineData("dominant-baseline=\"central\"", SvgTextBaseline.Central)]
    [InlineData("dominant-baseline=\"hanging\"", SvgTextBaseline.Hanging)]
    [InlineData("dominant-baseline=\"text-before-edge\"", SvgTextBaseline.TextTop)]
    [InlineData("dominant-baseline=\"text-top\"", SvgTextBaseline.TextTop)]
    [InlineData("dominant-baseline=\"ideographic\"", SvgTextBaseline.TextBottom)]
    [InlineData("alignment-baseline=\"middle\"", SvgTextBaseline.Middle)]
    [InlineData("dominant-baseline=\"auto\"", SvgTextBaseline.Alphabetic)]
    [InlineData("dominant-baseline=\"nonsense\"", SvgTextBaseline.Alphabetic)]
    public void A_baseline_is_read_from_dominant_or_alignment_baseline(string attribute, SvgTextBaseline baseline) =>
        Assert.Equal(baseline, Assert.Single(Single($"<text {attribute}>x</text>").Runs).Baseline);

    [Fact]
    public void A_dominant_baseline_is_inherited_and_an_alignment_baseline_holds_for_its_own_element_only()
    {
        SvgText text = Single("<g dominant-baseline=\"central\"><text>a<tspan alignment-baseline=\"hanging\">b<tspan>c</tspan></tspan></text></g>");

        Assert.Equal([SvgTextBaseline.Central, SvgTextBaseline.Hanging, SvgTextBaseline.Central], text.Runs.Select(static run => run.Baseline));
    }

    private static SvgText Single(string body)
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns}>{body}{Box}</svg>");
        Assert.Null(drawing.Problem);
        return Assert.Single(drawing.Texts);
    }

    private static XElement File(SvgDrawing drawing)
    {
        Assert.NotNull(drawing.File);
        return XElement.Parse(Encoding.UTF8.GetString(drawing.File.Value.Span));
    }

    private static void AssertNear((double X, double Y) expected, (double X, double Y) actual)
    {
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
    }
}
