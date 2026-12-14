using System.Text;
using System.Xml.Linq;
using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// A drawing's styles reach its shapes and its text as presentation attributes (images of 2026-12-04, D-P8-82): a <c>style</c>
/// attribute and the simple rules of a <c>style</c> element, in SVG's cascade, through the same allowlist and check an attribute
/// passes, so nothing new gets in; everything else in a stylesheet is ignored rule by rule and never fetched.
/// </summary>
public sealed class SvgStyleTests
{
    private const string Ns = "xmlns=\"http://www.w3.org/2000/svg\"";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    [Fact]
    public void A_style_attribute_wins_over_the_presentation_attribute_and_becomes_one()
    {
        XElement rect = Rect("<rect id=\"r\" width=\"1\" height=\"1\" fill=\"red\" style=\"fill: blue ; stroke:#0f0!important\"/>");

        Assert.Equal(("blue", "#0f0", null), ((string?)rect.Attribute("fill"), (string?)rect.Attribute("stroke"), (string?)rect.Attribute("style")));
    }

    [Fact]
    public void A_stop_styled_inline_keeps_its_colour()
    {
        XElement root = Cleaned($"<svg {Ns}><defs><linearGradient id=\"g\"><stop offset=\"1\" style=\"stop-color:#0000ff;stop-opacity:.5\"/></linearGradient></defs><rect width=\"1\" height=\"1\" fill=\"url(#g)\"/></svg>");

        XElement stop = root.Descendants(Svg + "stop").Single();
        Assert.Equal(("#0000ff", ".5"), ((string?)stop.Attribute("stop-color"), (string?)stop.Attribute("stop-opacity")));
    }

    [Fact]
    public void Rules_apply_by_weight_then_order_and_the_style_attribute_wins_over_them_all()
    {
        const string Sheet = "rect { fill: red; stroke-width: 1 } .a { fill: green } #r { fill: blue } .a { stroke: black } rect.a { stroke-width: 3 } .b { stroke-width: 9 } .a { opacity: .2 } .a { opacity: .4 } * { stroke-linecap: round }";

        XElement root = Cleaned($"<svg {Ns}><style>{Sheet}</style><rect id=\"r\" class=\"a b\" width=\"1\" height=\"1\" fill=\"pink\"/><rect class=\"a\" width=\"1\" height=\"1\"/><rect width=\"1\" height=\"1\" id=\"r2\" style=\"fill: purple\"/><circle r=\"1\" class=\"b\"/></svg>");

        XElement[] rects = [.. root.Elements(Svg + "rect")];
        Assert.Equal(("blue", "black", "3", ".4", "round"), Paint(rects[0]));
        Assert.Equal(("green", "black", "3", ".4", "round"), Paint(rects[1]));
        Assert.Equal(("purple", null, "1", null, "round"), Paint(rects[2]));
        Assert.Equal("9", (string?)root.Element(Svg + "circle")?.Attribute("stroke-width"));
    }

    [Fact]
    public void A_rule_wins_over_a_presentation_attribute()
    {
        XElement rect = Rect("<style>.a { fill: red }</style><rect class=\"a\" width=\"1\" height=\"1\" fill=\"blue\"/>");

        Assert.Equal("red", (string?)rect.Attribute("fill"));
    }

    [Fact]
    public void Text_rules_and_the_font_shorthand_reach_the_drawn_text()
    {
        SvgDrawing drawing = SvgCleaner.Clean($"<svg {Ns}><style><![CDATA[ .label {{ font: italic bold 12px/1.5 \"Courier New\", monospace; text-anchor: middle; fill: #123456 }} text {{ dominant-baseline: central; font-size: 30px }} ]]></style><text class=\"label\" x=\"5\" y=\"5\">L</text><rect width=\"1\" height=\"1\"/></svg>");

        SvgTextChunk chunk = Assert.Single(Assert.Single(drawing.Texts).Chunks);
        Assert.Equal(SvgTextAnchor.Middle, chunk.Anchor);
        Assert.Equal(new SvgTextRun("L", 0, 0, 12, 700, true, SvgFontKind.Mono, 0xFF123456, SvgTextBaseline.Central), Assert.Single(chunk.Runs));
    }

    [Theory]
    [InlineData("font: 14px sans-serif", 14, 400, false, SvgFontKind.Sans)]
    [InlineData("font: 300 2em Georgia, serif", 32, 300, false, SvgFontKind.Serif)]
    [InlineData("font: oblique small-caps 10px / 2 monospace", 10, 400, true, SvgFontKind.Mono)]
    [InlineData("font-weight: 900; font: 11px Arial", 11, 400, false, SvgFontKind.Sans)]
    [InlineData("font: bold; font-size: 9px", 9, 400, false, SvgFontKind.Sans)]
    [InlineData("font: caption", 16, 400, false, SvgFontKind.Sans)]
    public void The_font_shorthand_sets_its_longhands_as_CSS_does(string style, double size, int weight, bool italic, SvgFontKind font)
    {
        SvgTextRun run = Assert.Single(Assert.Single(SvgCleaner.Clean($"<svg {Ns}><text style=\"{style}\">x</text></svg>").Texts).Runs);

        Assert.Equal((size, weight, italic, font), (run.FontSize, run.Weight, run.Italic, run.Font));
    }

    [Fact]
    public void Selectors_and_at_rules_that_are_not_simple_are_ignored_rule_by_rule_and_never_refuse_the_drawing()
    {
        const string Sheet =
            "@charset \"utf-8\"; @import url(https://e.org/a.css); @import 'https://e.org/b.css';"
            + "@font-face { font-family: x; src: url(https://e.org/f.woff) }"
            + "@media screen { rect { fill: red } } @supports (fill: red) { rect { fill: red } }"
            + "svg rect { fill: red } rect:hover { fill: red } rect[x] { fill: red } g > rect { fill: red } g + rect { fill: red } g ~ rect { fill: red } ::selection { fill: red }"
            + ".ok, svg .no, :root { stroke: green } rect { stroke-width: 2 } } rect { fill: red";

        XElement rect = Rect($"<style>{Sheet}</style><rect class=\"ok\" width=\"1\" height=\"1\"/>");

        Assert.Equal((null, "green", "2"), ((string?)rect.Attribute("fill"), (string?)rect.Attribute("stroke"), (string?)rect.Attribute("stroke-width")));
    }

    [Theory]
    [InlineData("fill: url(http://e.org/x.svg#g)")]
    [InlineData("fill: url('//host/share/x.svg#g')")]
    [InlineData("fill: url(file:///C:/x.svg#g)")]
    [InlineData("fill: url(#g) url(https://e.org/x)")]
    [InlineData("fill: expression(alert(1))")]
    [InlineData("fill: javascript:alert(1)")]
    [InlineData("fill: r\\65 d")]
    [InlineData("fill: var(--accent)")]
    [InlineData("fill: attr(data-x)")]
    [InlineData("fill: calc(1px + 1px)")]
    [InlineData("fill: image-set('https://e.org/a.png' 1x)")]
    [InlineData("fill: initial")]
    [InlineData("fill: red /* </style><script>alert(1)</script> */")]
    public void A_value_that_could_fetch_run_or_cannot_be_read_is_dropped_from_a_rule_and_from_a_style_attribute(string declaration)
    {
        XElement fromRule = Rect($"<style><![CDATA[rect {{ {declaration} }}]]></style><rect width=\"1\" height=\"1\"/>");
        XElement fromAttribute = Rect($"<rect width=\"1\" height=\"1\" style=\"{declaration.Replace("\"", "&quot;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)}\"/>");

        Assert.All([(string?)fromRule.Attribute("fill"), (string?)fromAttribute.Attribute("fill")], static fill => Assert.True(fill is null or "red", fill));
        Assert.DoesNotContain("e.org", fromRule.Parent!.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("script", fromRule.Parent!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_style_sets_nothing_an_attribute_could_not_and_never_a_transform_a_filter_or_a_fetch()
    {
        const string Declarations = "behavior: url(x.htc); -moz-binding: url(https://e.org/x.xml#b); background-image: url(https://e.org/a.png); filter: url(#f); mask: url(#m); cursor: url(https://e.org/c.cur), auto; marker-start: url(#m); transform: rotate(45deg); content: 'x'; src: url(https://e.org/f.woff); onclick: alert(1); href: https://e.org";

        XElement rule = Rect($"<style>rect {{ {Declarations} }}</style><rect width=\"1\" height=\"1\"/>");
        XElement inline = Rect($"<rect width=\"1\" height=\"1\" style=\"{Declarations}\"/>");

        Assert.Equal(["width", "height"], rule.Attributes().Select(static a => a.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal(["width", "height"], inline.Attributes().Select(static a => a.Name.LocalName), StringComparer.Ordinal);
    }

    [Fact]
    public void A_style_element_never_reaches_the_renderer_and_one_of_another_type_or_for_print_is_ignored()
    {
        XElement root = Cleaned($"<svg {Ns}><style type=\"text/less\">rect {{ fill: red }}</style><style media=\"print\">rect {{ stroke: red }}</style><style type=\"text/css\" media=\"all\">rect {{ stroke-width: 4 }}</style><rect width=\"1\" height=\"1\"/></svg>");

        Assert.Equal(["rect"], root.Elements().Select(static e => e.Name.LocalName), StringComparer.Ordinal);
        XElement rect = root.Elements(Svg + "rect").Single();
        Assert.Equal((null, null, "4"), ((string?)rect.Attribute("fill"), (string?)rect.Attribute("stroke"), (string?)rect.Attribute("stroke-width")));
    }

    [Fact]
    public void Comments_hide_rules_and_an_unclosed_comment_hides_the_rest()
    {
        XElement rect = Rect("<style>/* rect { fill: red } */ rect { stroke: blue } &lt;!-- rect { stroke-width: 2 } --&gt; /* rect { opacity: .5 }</style><rect width=\"1\" height=\"1\"/>");

        Assert.Equal((null, "blue", "2", null), ((string?)rect.Attribute("fill"), (string?)rect.Attribute("stroke"), (string?)rect.Attribute("stroke-width"), (string?)rect.Attribute("opacity")));
    }

    [Theory]
    [InlineData(".c{0}{{fill:red}}")]
    [InlineData("a b{0}{{fill:red}}")]
    [InlineData("@x{0};")]
    [InlineData("{{{{{{{0}")]
    [InlineData("rect{{fill:red;stroke:blue;{0}}}")]
    public void A_huge_stylesheet_is_read_quickly_and_never_refuses_the_drawing(string rule)
    {
        var sheet = new StringBuilder();
        for (int index = 0; sheet.Length < SvgCleaner.MaxSourceCharacters - 2_000; index++)
        {
            sheet.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, rule, index)).Append('\n');
        }

        string source = $"<svg {Ns}><style>{sheet}</style>{string.Concat(Enumerable.Repeat("<rect class=\"c1 c2\" width=\"1\" height=\"1\"/>", 40))}</svg>";

        (SvgDrawing drawing, TimeSpan fastest) = Fastest(source);

        Assert.True(fastest < TimeSpan.FromSeconds(2), $"the fastest of three readings took {fastest.TotalSeconds:F2} s");
        Assert.Null(drawing.Problem);
    }

    [Fact]
    public void Many_heavy_rules_matching_many_elements_are_applied_within_a_bound_on_the_work()
    {
        string sheet = string.Concat(Enumerable.Range(0, SvgStyles.MaxSelectors).Select(static index => $"rect.a.b.c.d.e.f.g{{fill:red;stroke:blue;stroke-width:{index}}}"));
        string rects = string.Concat(Enumerable.Repeat("<rect class=\"a b c d e f g h\" width=\"1\" height=\"1\"/>", 2_000));

        (SvgDrawing drawing, TimeSpan fastest) = Fastest($"<svg {Ns}><style>{sheet}</style>{rects}</svg>");

        Assert.True(fastest < TimeSpan.FromSeconds(2), $"the fastest of three readings took {fastest.TotalSeconds:F2} s");
        Assert.Null(drawing.Problem);
        XElement[] drawn = [.. XElement.Parse(Encoding.UTF8.GetString(drawing.Svg!.Value.Span)).Elements(Svg + "rect")];
        Assert.Equal(("red", "1999"), ((string?)drawn[0].Attribute("fill"), (string?)drawn[0].Attribute("stroke-width")));

        // The bound stops the rules short of the last rectangle: each looks at 2,000 rules of seven classes and sets 6,000 values,
        // 22,000 of the 4,000,000 the bound allows, so about 180 are styled (2026-12-11: the classes looked up count too).
        Assert.Null((string?)drawn[^1].Attribute("fill"));
        TestContext.Current.SendDiagnosticMessage(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"fastest reading {fastest.TotalMilliseconds:F0} ms, {drawn.Count(static rect => rect.Attribute("fill") is not null)} of {drawn.Length} styled"));
    }

    [Fact]
    public void Selectors_past_the_cap_are_ignored()
    {
        string sheet = string.Concat(Enumerable.Range(0, SvgStyles.MaxSelectors).Select(static index => $".x{index}{{stroke:blue}}")) + " rect { fill: red }";

        XElement rect = Rect($"<style>{sheet}</style><rect width=\"1\" height=\"1\"/>");

        Assert.Null((string?)rect.Attribute("fill"));
    }

    /// <summary>
    /// The drawing, and the fastest of up to three readings of <paramref name="source"/> (2026-12-11): work that grows past the bound is
    /// slow in every one, while a machine busy with other tests slows only some. It stops at the first within two seconds.
    /// </summary>
    private static (SvgDrawing Drawing, TimeSpan Fastest) Fastest(string source)
    {
        SvgDrawing? drawing = null;
        TimeSpan fastest = TimeSpan.MaxValue;
        for (int reading = 0; reading < 3 && fastest >= TimeSpan.FromSeconds(2); reading++)
        {
            long started = TimeProvider.System.GetTimestamp();
            drawing = SvgCleaner.Clean(source);
            TimeSpan took = TimeProvider.System.GetElapsedTime(started);
            fastest = took < fastest ? took : fastest;
        }

        return (drawing!, fastest);
    }

    private static (string?, string?, string?, string?, string?) Paint(XElement element) =>
        ((string?)element.Attribute("fill"), (string?)element.Attribute("stroke"), (string?)element.Attribute("stroke-width"), (string?)element.Attribute("opacity"), (string?)element.Attribute("stroke-linecap"));

    private static XElement Rect(string body) => Cleaned($"<svg {Ns}>{body}</svg>").Elements(Svg + "rect").Single();

    private static XElement Cleaned(string source)
    {
        SvgDrawing drawing = SvgCleaner.Clean(source);
        Assert.Null(drawing.Problem);
        return XElement.Parse(Encoding.UTF8.GetString(drawing.Svg!.Value.Span));
    }
}
