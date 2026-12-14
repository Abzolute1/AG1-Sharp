using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// Where a drawing's text lands over its picture (images of 2026-12-04, D-P8-82): a line anchored by its whole width, each baseline
/// where its baseline keyword puts it, a text block's pixels drawn one to one into the drawing's box at any scale, and the
/// transforms and colours the reader takes from SVG read as SVG reads them.
/// </summary>
public sealed class SvgTextLayoutTests
{
    private static readonly SvgTextRun Run = new("Label", 0, 0, 10, 400, false, SvgFontKind.Sans, SvgColor.Black, SvgTextBaseline.Alphabetic);

    [Fact]
    public void A_start_anchored_run_sets_its_baseline_on_y_and_starts_at_x()
    {
        SvgMatrix placed = Assert.Single(SvgTextLayout.Place(Text(Chunk(10, 20, SvgTextAnchor.Start, Run)), SvgMatrix.Identity, [(30, 8)]));

        AssertNear((10, 12), placed.Apply(0, 0));
        AssertNear((40, 20), placed.Apply(30, 8));
    }

    [Theory]
    [InlineData(SvgTextAnchor.Start, 10, 40)]
    [InlineData(SvgTextAnchor.Middle, -10, 20)]
    [InlineData(SvgTextAnchor.End, -30, 0)]
    public void A_line_of_two_runs_is_anchored_by_its_whole_width(SvgTextAnchor anchor, double first, double second)
    {
        IReadOnlyList<SvgMatrix> placed = SvgTextLayout.Place(Text(Chunk(10, 0, anchor, Run, Run with { Text = "x" })), SvgMatrix.Identity, [(30, 0), (10, 0)]);

        Assert.Equal([first, second], placed.Select(static matrix => Math.Round(matrix.Apply(0, 0).X, 9)));
    }

    [Theory]
    [InlineData(SvgTextBaseline.Alphabetic, 0)]
    [InlineData(SvgTextBaseline.Middle, 0.26)]
    [InlineData(SvgTextBaseline.Central, 0.35)]
    [InlineData(SvgTextBaseline.Hanging, 0.72)]
    [InlineData(SvgTextBaseline.TextTop, 0.9)]
    [InlineData(SvgTextBaseline.TextBottom, -0.21)]
    public void A_baseline_keyword_moves_the_alphabetic_baseline_below_y_by_a_part_of_the_font_size(SvgTextBaseline baseline, double ems)
    {
        SvgMatrix placed = Assert.Single(SvgTextLayout.Place(Text(Chunk(0, 100, SvgTextAnchor.Start, Run with { Baseline = baseline })), SvgMatrix.Identity, [(30, 8)]));

        Assert.Equal(100 + (ems * 10), placed.Apply(0, 8).Y, 9);
    }

    [Fact]
    public void A_text_shown_larger_is_set_in_a_larger_font_and_its_pixels_land_one_to_one()
    {
        var text = new SvgText(SvgMatrix.Scaling(2, 2), [Chunk(5, 10, SvgTextAnchor.Middle, Run)]);
        var view = SvgMatrix.Scaling(1.5, 1.5);

        double scale = SvgTextLayout.Scale(text, view);
        SvgMatrix placed = Assert.Single(SvgTextLayout.Place(text, view, [(60, 24)]));

        Assert.Equal((3d, 30d), (scale, SvgTextLayout.FontSize(Run, scale)));
        AssertNear((-15, 6), placed.Apply(0, 0));
        AssertNear((45, 30), placed.Apply(60, 24));
    }

    [Fact]
    public void A_line_with_no_x_or_y_goes_on_from_where_the_line_before_it_ended_and_dy_stays()
    {
        SvgText text = Text(
            Chunk(10, 20, SvgTextAnchor.Middle, Run),
            new SvgTextChunk(null, 50, SvgTextAnchor.Start, [Run with { Dx = 2, Dy = 3 }, Run]));

        IReadOnlyList<SvgMatrix> placed = SvgTextLayout.Place(text, SvgMatrix.Identity, [(20, 0), (10, 0), (5, 0)]);

        Assert.Equal([(0d, 20d), (22d, 53d), (32d, 53d)], placed.Select(static matrix => (Math.Round(matrix.Apply(0, 0).X, 9), Math.Round(matrix.Apply(0, 0).Y, 9))));
    }

    [Fact]
    public void A_font_size_is_held_between_one_pixel_and_a_thousand_and_text_shown_at_no_size_is_not_placed()
    {
        Assert.Equal(1, SvgTextLayout.FontSize(Run with { FontSize = 0.001 }, 1));
        Assert.Equal(1_000, SvgTextLayout.FontSize(Run with { FontSize = 1e7 }, 1));
        Assert.Empty(SvgTextLayout.Place(new SvgText(SvgMatrix.Scaling(0, 0), [Chunk(0, 0, SvgTextAnchor.Start, Run)]), SvgMatrix.Identity, [(1, 1)]));
        Assert.Throws<ArgumentException>(() => SvgTextLayout.Place(Text(Chunk(0, 0, SvgTextAnchor.Start, Run)), SvgMatrix.Identity, []));
    }

    [Theory]
    [InlineData("translate(10) scale(2)", 1, 0, 12, 0)]
    [InlineData("scale(2) translate(10)", 1, 0, 22, 0)]
    [InlineData("rotate(90 10 10)", 10, 0, 20, 10)]
    [InlineData("matrix(1,0,0,1,5,6)", 0, 0, 5, 6)]
    [InlineData("skewX(45)", 0, 1, 1, 1)]
    [InlineData("  translate( 1 , 2 ) ,scale(3)  ", 1, 1, 4, 5)]
    [InlineData("", 7, 8, 7, 8)]
    public void A_transform_list_is_applied_last_first(string transform, double x, double y, double expectedX, double expectedY)
    {
        SvgMatrix? matrix = SvgMatrix.Parse(transform);

        Assert.NotNull(matrix);
        AssertNear((expectedX, expectedY), matrix.Value.Apply(x, y));
    }

    [Theory]
    [InlineData("translate(1")]
    [InlineData("rotate(1, 2)")]
    [InlineData("scale(a)")]
    [InlineData("matrix(1 2 3 4 5 6 7)")]
    [InlineData("perspective(2)")]
    [InlineData("translate(1e999)")]
    public void A_transform_that_cannot_be_read_is_null(string transform) =>
        Assert.Null(SvgMatrix.Parse(transform));

    [Theory]
    [InlineData("#abc", 0xFFAABBCCu)]
    [InlineData("#abcd", 0xDDAABBCCu)]
    [InlineData("#A1B2C3", 0xFFA1B2C3u)]
    [InlineData("#a1b2c380", 0x80A1B2C3u)]
    [InlineData("rgb(255, 0, 0)", 0xFFFF0000u)]
    [InlineData("rgba(0,0,255,0.5)", 0x800000FFu)]
    [InlineData("rgb(100% 0% 0% / 50%)", 0x80FF0000u)]
    [InlineData("hsl(120, 100%, 50%)", 0xFF00FF00u)]
    [InlineData("hsla(240deg 100% 25% / 1)", 0xFF000080u)]
    [InlineData("RebeccaPurple", 0xFF663399u)]
    [InlineData(" white ", 0xFFFFFFFFu)]
    [InlineData("transparent", 0u)]
    public void A_colour_is_read_in_every_form_css_writes(string text, uint color) =>
        Assert.Equal(color, SvgColor.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#ggg")]
    [InlineData("notacolour")]
    [InlineData("rgb(1,2)")]
    [InlineData("url(#g)")]
    [InlineData("hsl(1, 2, 3)")]
    public void Anything_else_is_not_a_colour(string text) =>
        Assert.Null(SvgColor.Parse(text));

    private static SvgTextChunk Chunk(double x, double y, SvgTextAnchor anchor, params SvgTextRun[] runs) => new(x, y, anchor, runs);

    private static SvgText Text(params SvgTextChunk[] chunks) => new(SvgMatrix.Identity, chunks);

    private static void AssertNear((double X, double Y) expected, (double X, double Y) actual)
    {
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
    }
}
