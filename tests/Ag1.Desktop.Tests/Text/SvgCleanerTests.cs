using System.Text;
using System.Xml.Linq;
using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// A model's SVG is untrusted (plan §7.9): only what Direct2D's SVG renderer draws, and nothing that reaches outside the
/// drawing, is kept; a drawing over a cap or not XML is refused with one plain sentence; and a drawing that is fine comes out
/// looking as it went in, at one fixed size.
/// </summary>
public sealed class SvgCleanerTests
{
    private const string Ns = "xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\"";
    private const string Box = "<rect width=\"10\" height=\"10\"/>";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";

    [Fact]
    public void A_script_element_is_removed_with_everything_inside_it()
    {
        XElement root = Cleaned($"<svg {Ns}><script>alert(1)</script><g><script type=\"text/javascript\"><![CDATA[fetch('https://e.org')]]></script>{Box}</g></svg>");

        Assert.Empty(root.Descendants(Svg + "script"));
        Assert.DoesNotContain("alert", root.ToString(), StringComparison.Ordinal);
        Assert.Single(root.Descendants(Svg + "rect"));
    }

    [Fact]
    public void Event_attributes_such_as_onload_and_onclick_are_removed()
    {
        XElement root = Cleaned($"<svg {Ns} onload=\"alert(1)\"><rect width=\"10\" height=\"10\" onclick=\"alert(2)\" onmouseover=\"x()\" fill=\"red\"/></svg>");

        Assert.DoesNotContain(root.DescendantsAndSelf().Attributes(), static a => a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("red", (string?)root.Element(Svg + "rect")?.Attribute("fill"));
    }

    [Fact]
    public void A_foreign_object_holding_html_is_removed()
    {
        XElement root = Cleaned($"<svg {Ns}><foreignObject width=\"100\" height=\"100\"><div xmlns=\"http://www.w3.org/1999/xhtml\"><iframe src=\"https://e.org\"/></div></foreignObject>{Box}</svg>");

        Assert.Equal(["rect"], root.Elements().Select(static e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.DoesNotContain("e.org", root.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xlink:href=\"https://e.org/a.svg#x\"")]
    [InlineData("href=\"http://e.org/a.svg#x\"")]
    [InlineData("xlink:href=\"file:///C:/Windows/win.ini#x\"")]
    [InlineData("href=\"//host/share/a.svg#x\"")]
    [InlineData("xlink:href=\"other.svg#x\"")]
    [InlineData("xlink:href=\"#x\" href=\"https://e.org/a.svg#x\"")]
    public void A_use_of_anything_but_the_drawings_own_id_is_removed(string href)
    {
        XElement root = Cleaned($"<svg {Ns}><use {href}/>{Box}</svg>");

        Assert.All(root.Descendants(Svg + "use"), static use => Assert.Equal("#x", (string?)use.Attribute(Xlink + "href")));
        Assert.DoesNotContain("e.org", root.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xlink:href=\"https://e.org/a.png\"")]
    [InlineData("href=\"file:///C:/Users/a.png\"")]
    [InlineData("href=\"//host/share/a.png\"")]
    [InlineData("xlink:href=\"picture.png\"")]
    [InlineData("href=\"data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciLz4=\"")]
    [InlineData("href=\"data:image/png;base64,R0lGODlhAQABAAAAACw=\"")]
    [InlineData("href=\"data:image/png;base64,not base64 at all\"")]
    [InlineData("href=\"data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==\"")]
    public void An_image_that_is_not_png_or_jpeg_data_held_in_the_drawing_is_removed(string href)
    {
        XElement root = Cleaned($"<svg {Ns}><image width=\"10\" height=\"10\" {href}/>{Box}</svg>");

        Assert.Empty(root.Descendants(Svg + "image"));
    }

    [Theory]
    [InlineData("image/png", Png)]
    [InlineData("image/jpeg", "/9j/4AAQSkZJRgABAQ==")]
    public void A_png_or_jpeg_held_as_data_whose_bytes_are_what_they_say_is_kept(string type, string base64)
    {
        XElement root = Cleaned($"<svg {Ns}><image width=\"10\" height=\"10\" href=\"data:{type};base64,{base64}\"/></svg>");

        XElement image = Assert.Single(root.Descendants(Svg + "image"));
        Assert.Equal($"data:{type};base64,{base64}", (string?)image.Attribute(Xlink + "href"));
    }

    [Theory]
    [InlineData("fill=\"url(http://e.org/x.svg#g)\"", "fill")]
    [InlineData("fill=\"url(#g) url(https://e.org/x)\"", "fill")]
    [InlineData("stroke=\"url('//host/x#g')\"", "stroke")]
    [InlineData("clip-path=\"url(file:///C:/x.svg#c)\"", "clip-path")]
    [InlineData("fill=\"expression(alert(1))\"", "fill")]
    [InlineData("fill=\"javascript:alert(1)\"", "fill")]
    [InlineData("fill=\"r\\65 d\"", "fill")]
    public void A_value_that_reaches_outside_the_drawing_or_could_run_is_dropped(string attribute, string name)
    {
        XElement root = Cleaned($"<svg {Ns}><rect width=\"10\" height=\"10\" {attribute}/></svg>");

        Assert.Null(root.Element(Svg + "rect")?.Attribute(name));
    }

    [Fact]
    public void A_style_attribute_keeps_only_safe_presentation_declarations()
    {
        XElement root = Cleaned($"<svg {Ns}><rect width=\"10\" height=\"10\" style=\"@import 'https://e.org/x.css'; fill: url(https://e.org/x); stroke: blue; behavior: url(x.htc); stroke-width: 2; background: url(#g); opacity: .5\"/></svg>");

        // D-P8-82: the safe declarations are written as presentation attributes, and the style attribute itself is gone.
        Assert.Equal(["width", "height", "stroke", "stroke-width", "opacity"], root.Element(Svg + "rect")!.Attributes().Select(static a => a.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal(("blue", "2", ".5"), ((string?)root.Element(Svg + "rect")?.Attribute("stroke"), (string?)root.Element(Svg + "rect")?.Attribute("stroke-width"), (string?)root.Element(Svg + "rect")?.Attribute("opacity")));
    }

    [Fact]
    public void A_style_element_and_its_import_are_removed()
    {
        XElement root = Cleaned($"<svg {Ns}><style>@import url(https://e.org/x.css); rect {{ fill: url(https://e.org/p) }}</style>{Box}</svg>");

        Assert.Equal(["rect"], root.Elements().Select(static e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.DoesNotContain("import", root.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_local_paint_reference_is_kept_in_every_form_a_model_writes()
    {
        XElement root = Cleaned($"<svg {Ns}><rect width=\"1\" height=\"1\" fill=\"url(#g)\" stroke=\" url( '#g' ) \" clip-path='url(\"#c\")' style=\"fill: url(#g)\"/></svg>");

        XElement rect = Assert.Single(root.Elements(Svg + "rect"));
        Assert.Equal(("url(#g)", " url( '#g' ) ", "url(\"#c\")", null), ((string?)rect.Attribute("fill"), (string?)rect.Attribute("stroke"), (string?)rect.Attribute("clip-path"), (string?)rect.Attribute("style")));
    }

    [Fact]
    public void A_document_type_with_an_entity_bomb_is_refused_quickly()
    {
        var entities = new StringBuilder("<!ENTITY a0 \"lollollollol\">");
        for (int level = 1; level <= 10; level++)
        {
            entities.Append(System.Globalization.CultureInfo.InvariantCulture, $"<!ENTITY a{level} \"{string.Concat(Enumerable.Repeat($"&a{level - 1};", 10))}\">");
        }

        long started = TimeProvider.System.GetTimestamp();

        SvgDrawing drawing = SvgCleaner.Clean($"<?xml version=\"1.0\"?><!DOCTYPE svg [{entities}]><svg {Ns}><text>&a10;</text>{Box}</svg>");

        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(2));
        AssertRefused(SvgCleaner.Unreadable, drawing);
    }

    [Theory]
    [InlineData("<!DOCTYPE svg [<!ENTITY x SYSTEM \"file:///C:/Windows/win.ini\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><desc>&x;</desc><rect width=\"1\" height=\"1\"/></svg>")]
    [InlineData("<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\"><svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"1\" height=\"1\"/></svg>")]
    public void A_document_type_or_an_external_entity_is_refused(string source) =>
        AssertRefused(SvgCleaner.Unreadable, SvgCleaner.Clean(source));

    [Theory]
    [InlineData("100000", "50000", 640, 320)]
    [InlineData("1000", "3000px", 160, 480)]
    [InlineData("4000", "4000", 480, 480)]
    public void A_huge_drawing_is_scaled_into_the_most_shown_and_keeps_its_aspect(string width, string height, double expectedWidth, double expectedHeight)
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns} width=\"{width}\" height=\"{height}\">{Box}</svg>");

        Assert.Equal((expectedWidth, expectedHeight), (drawing.Width, drawing.Height));
        XElement root = Root(drawing);
        Assert.Equal((expectedWidth.ToString(System.Globalization.CultureInfo.InvariantCulture), expectedHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)), ((string?)root.Attribute("width"), (string?)root.Attribute("height")));
        Assert.Equal($"0 0 {width.Replace("px", string.Empty, StringComparison.Ordinal)} {height.Replace("px", string.Empty, StringComparison.Ordinal)}", (string?)root.Attribute("viewBox"));
    }

    [Theory]
    [InlineData(null, null, null, 300, 150, "0 0 300 150")]
    [InlineData(null, null, "0 0 800 400", 640, 320, "0 0 800 400")]
    [InlineData("10cm", "5cm", "-5 -5 200 100", 200, 100, "-5 -5 200 100")]
    [InlineData("100%", "100%", "0,0,40,20", 40, 20, "0,0,40,20")]
    [InlineData("50", null, "0 0 100 50", 50, 25, "0 0 100 50")]
    [InlineData(null, "60px", "0 0 100 50", 120, 60, "0 0 100 50")]
    [InlineData("0.2", "0.1", null, 1, 1, "0 0 0.2 0.1")]
    [InlineData("24", "24", "0 0 0 0", 24, 24, "0 0 24 24")]
    public void The_size_comes_from_pixels_then_the_view_box_then_the_default(string? width, string? height, string? viewBox, double expectedWidth, double expectedHeight, string expectedViewBox)
    {
        string attributes = string.Concat(width is null ? string.Empty : $" width=\"{width}\"", height is null ? string.Empty : $" height=\"{height}\"", viewBox is null ? string.Empty : $" viewBox=\"{viewBox}\"");

        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns}{attributes}>{Box}</svg>");

        Assert.Equal((expectedWidth, expectedHeight), (drawing.Width, drawing.Height));
        Assert.Equal(expectedViewBox, (string?)Root(drawing).Attribute("viewBox"));
    }

    [Fact]
    public void A_source_over_the_cap_is_too_large()
    {
        string padding = new(' ', SvgCleaner.MaxSourceCharacters);

        AssertRefused(SvgCleaner.TooLarge, SvgCleaner.Clean($"<svg {Ns}>{Box}{padding}</svg>"));
    }

    [Fact]
    public void Nesting_deeper_than_the_cap_is_too_large_and_nesting_at_the_cap_is_drawn()
    {
        static string Nested(int depth) =>
            $"<svg {Ns}>{string.Concat(Enumerable.Repeat("<g>", depth - 2))}{Box}{string.Concat(Enumerable.Repeat("</g>", depth - 2))}</svg>";

        AssertRefused(SvgCleaner.TooLarge, SvgCleaner.Clean(Nested(SvgCleaner.MaxDepth + 1)));
        Assert.Null(SvgCleaner.Clean(Nested(SvgCleaner.MaxDepth)).Problem);
    }

    [Fact]
    public void More_elements_than_the_cap_is_too_large_and_the_cap_itself_is_drawn()
    {
        static string Many(int elements) => $"<svg {Ns}>{string.Concat(Enumerable.Repeat(Box, elements - 1))}</svg>";

        AssertRefused(SvgCleaner.TooLarge, SvgCleaner.Clean(Many(SvgCleaner.MaxElements + 1)));
        Assert.Equal(SvgCleaner.MaxElements - 1, Root(SvgCleaner.Clean(Many(SvgCleaner.MaxElements))).Elements().Count());
    }

    [Theory]
    [InlineData("<g id=\"a\"><rect width=\"1\" height=\"1\"/><use xlink:href=\"#a\"/></g>")]
    [InlineData("<defs><g id=\"a\"><use href=\"#b\"/></g><g id=\"b\"><use href=\"#a\"/></g></defs><use href=\"#a\"/>")]
    [InlineData("<defs><clipPath id=\"c\"><rect width=\"1\" height=\"1\" clip-path=\"url(#c)\"/></clipPath></defs><rect width=\"1\" height=\"1\" clip-path=\"url(#c)\"/>")]
    public void References_that_loop_are_refused_as_too_large(string body) =>
        AssertRefused(SvgCleaner.TooLarge, SvgCleaner.Clean($"<svg {Ns}>{body}</svg>"));

    [Fact]
    public void Ten_levels_of_ten_uses_each_are_refused_quickly_and_a_shape_used_a_hundred_times_is_drawn()
    {
        var levels = new StringBuilder("<defs><rect id=\"g0\" width=\"1\" height=\"1\"/>");
        for (int level = 1; level <= 10; level++)
        {
            levels.Append(System.Globalization.CultureInfo.InvariantCulture, $"<g id=\"g{level}\">{string.Concat(Enumerable.Repeat($"<use href=\"#g{level - 1}\"/>", 10))}</g>");
        }

        long started = TimeProvider.System.GetTimestamp();

        SvgDrawing bomb = SvgCleaner.Clean($"<svg {Ns}>{levels}</defs><use href=\"#g10\"/></svg>");

        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(2));
        AssertRefused(SvgCleaner.TooLarge, bomb);
        XElement reused = Cleaned($"<svg {Ns}><defs><path id=\"p\" d=\"M0 0 L1 1\"/></defs>{string.Concat(Enumerable.Repeat("<use href=\"#p\"/>", 100))}</svg>");
        Assert.Equal(100, reused.Elements(Svg + "use").Count());
    }

    [Fact]
    public void Animation_elements_are_removed_whatever_they_point_at()
    {
        XElement root = Cleaned($"<svg {Ns}><rect id=\"r\" width=\"10\" height=\"10\"><animate attributeName=\"fill\" values=\"url(https://e.org/a);red\" dur=\"1s\"/><set attributeName=\"href\" to=\"https://e.org\"/></rect><animate xlink:href=\"#r\" attributeName=\"x\" from=\"0\" to=\"10\"/><animateTransform href=\"https://e.org\"/><animateMotion path=\"M0 0\"/><a href=\"https://e.org\">{Box}</a></svg>");

        Assert.Equal(["rect"], root.Descendants().Select(static e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.DoesNotContain("e.org", root.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_is_taken_out_of_the_picture_and_read_to_be_drawn_over_it()
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns}><text x=\"1\" y=\"9\">Hello<tspan>there</tspan></text>{Box}</svg>");

        // D-P8-82: the renderer still gets no text, and the text is read instead of being left out.
        Assert.False(drawing.DroppedText);
        Assert.Equal(["rect"], Root(drawing).Descendants().Select(static e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal("Hellothere", drawing.Words);
        Assert.False(SvgCleaner.Clean($"<svg {Ns}>{Box}</svg>").DroppedText);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><use href=\"https://e.org/a.svg#x\"/><defs/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    public void A_drawing_with_nothing_left_to_draw_says_nothing_could_be_shown_safely(string source) =>
        AssertRefused(SvgCleaner.NothingSafe, SvgCleaner.Clean(source));

    [Theory]
    [InlineData("")]
    [InlineData("This is not a drawing.")]
    [InlineData("<svg><rect></svg>")]
    [InlineData("<html><body><svg/></body></html>")]
    [InlineData("<svg xmlns=\"http://example.org/other\"><rect width=\"1\" height=\"1\"/></svg>")]
    [InlineData("<svg>&nbsp;<rect width=\"1\" height=\"1\"/></svg>")]
    [InlineData("<svg><rect width=\"1\" height=\"1\"/></svg> and some words")]
    public void Anything_that_is_not_an_svg_document_says_it_could_not_be_shown(string source) =>
        AssertRefused(SvgCleaner.Unreadable, SvgCleaner.Clean(source));

    [Fact]
    public void A_drawing_without_namespaces_is_read_and_written_in_the_svg_namespace()
    {
        XElement root = Cleaned("  <svg width=\"20\" height=\"20\"><path id=\"p\" d=\"M0 0 L20 20\" stroke=\"black\"/><use xlink:href=\"#p\" x=\"2\"/><use href=\"#p\" x=\"4\"/></svg>\n");

        Assert.Equal(Svg + "svg", root.Name);
        Assert.Equal(["#p", "#p"], root.Elements(Svg + "use").Select(static use => (string?)use.Attribute(Xlink + "href")), StringComparer.Ordinal);
    }

    [Fact]
    public void A_valid_drawing_comes_out_with_every_element_and_attribute_that_shapes_how_it_looks()
    {
        const string Source =
            $"<svg {Ns} width=\"200\" height=\"100\" viewBox=\"0 0 200 100\" preserveAspectRatio=\"xMidYMid meet\">"
            + "<title>A test</title><desc>Shapes</desc>"
            + "<defs>"
            + "<linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\" gradientUnits=\"objectBoundingBox\" spreadMethod=\"pad\"><stop offset=\"0\" stop-color=\"#ff0000\" stop-opacity=\"1\"/><stop offset=\"1\" stop-color=\"#0000ff\"/></linearGradient>"
            + "<radialGradient id=\"r\" cx=\"0.5\" cy=\"0.5\" r=\"0.5\" fx=\"0.4\" fy=\"0.4\" gradientTransform=\"rotate(10)\" xlink:href=\"#g\"/>"
            + "<clipPath id=\"c\" clipPathUnits=\"userSpaceOnUse\"><rect x=\"0\" y=\"0\" width=\"150\" height=\"80\" rx=\"4\" ry=\"4\"/></clipPath>"
            + "<path id=\"p\" d=\"M10 10 L50 10 L30 40 Z\" fill=\"url(#g)\" stroke=\"#333\" stroke-width=\"2\" stroke-linejoin=\"round\" stroke-dasharray=\"4 2\" stroke-dashoffset=\"1\" stroke-miterlimit=\"4\" fill-rule=\"evenodd\"/>"
            + "</defs>"
            + "<g transform=\"translate(10,5) scale(1.5)\" clip-path=\"url(#c)\" opacity=\"0.9\" clip-rule=\"nonzero\">"
            + "<use xlink:href=\"#p\" x=\"20\" y=\"10\"/>"
            + "<circle cx=\"100\" cy=\"50\" r=\"30\" fill=\"url(#r)\" stroke=\"black\" stroke-opacity=\"0.5\" transform=\"rotate(45 100 50)\"/>"
            + "<ellipse cx=\"150\" cy=\"60\" rx=\"20\" ry=\"10\" fill=\"none\" stroke=\"red\" display=\"inline\" visibility=\"visible\"/>"
            + "<line x1=\"0\" y1=\"0\" x2=\"200\" y2=\"100\" stroke=\"green\" stroke-linecap=\"round\"/>"
            + "<polyline points=\"0,0 10,10 20,0\" fill=\"none\" stroke=\"blue\"/>"
            + "<polygon points=\"0,0 10,10 0,10\" fill=\"#abc\" fill-opacity=\"0.5\" color=\"red\"/>"
            + $"<image x=\"1\" y=\"1\" width=\"4\" height=\"4\" preserveAspectRatio=\"none\" xlink:href=\"data:image/png;base64,{Png}\"/>"
            + "</g></svg>";

        SvgDrawing drawing = SvgCleaner.Clean(Source);

        XElement source = XElement.Parse(Source);
        XElement cleaned = Root(drawing);
        List<XElement> expected = [.. source.DescendantsAndSelf().Where(static e => e.Name.LocalName is not ("title" or "desc"))];
        List<XElement> actual = [.. cleaned.DescendantsAndSelf()];
        Assert.Equal(expected.Select(static e => e.Name), actual.Select(static e => e.Name));
        for (int index = 0; index < expected.Count; index++)
        {
            Assert.Equal(Attributes(expected[index]), Attributes(actual[index]));
        }

        Assert.Equal((200d, 100d, null, false), (drawing.Width, drawing.Height, drawing.Problem, drawing.DroppedText));
    }

    private static XElement Cleaned(string source) => Root(SvgCleaner.Clean(source));

    private static XElement Root(SvgDrawing drawing)
    {
        Assert.Null(drawing.Problem);
        Assert.NotNull(drawing.Svg);
        return XElement.Parse(Encoding.UTF8.GetString(drawing.Svg.Value.Span));
    }

    private static void AssertRefused(string problem, SvgDrawing drawing)
    {
        Assert.Equal(problem, drawing.Problem);
        Assert.Null(drawing.Svg);
    }

    private static SortedDictionary<string, string> Attributes(XElement element) =>
        new(element.Attributes().Where(static a => !a.IsNamespaceDeclaration).ToDictionary(static a => a.Name.ToString(), static a => a.Value, StringComparer.Ordinal), StringComparer.Ordinal);
}
