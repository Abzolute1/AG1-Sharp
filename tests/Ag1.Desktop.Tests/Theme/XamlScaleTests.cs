using System.Globalization;
using System.Xml.Linq;
using Ag1.Desktop.Presentation.Design;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// AC-6.11's static scan (P6.4 contract 9 (a) to (c), on v11's scales): every <c>Margin</c>, <c>Padding</c>,
/// <c>Spacing</c>, <c>RowSpacing</c>, <c>ColumnSpacing</c>, <c>CornerRadius</c> and <c>FontSize</c> literal in the desktop's
/// XAML, as an attribute, a style's setter, or a resource the design tokens and the controls' lightweight styling define
/// (a <c>CornerRadius</c>, a padding or margin <c>Thickness</c>, a spacing or font size <c>x:Double</c>), is on the spacing,
/// radius or type scale; and the fonts are the bundled Geist files, one family for each weight the design uses.
/// </summary>
public sealed class XamlScaleTests
{
    private static readonly string[] SpacingProperties = ["Margin", "Padding", "Spacing", "RowSpacing", "ColumnSpacing"];
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static TheoryData<string> XamlFiles() =>
    [
        .. Directory.GetFiles(RepositoryPaths.Source("Ag1.Desktop"), "*.xaml", SearchOption.AllDirectories)
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(static path => Path.GetRelativePath(RepositoryPaths.Source("Ag1.Desktop"), path)),
    ];

    [Theory]
    [MemberData(nameof(XamlFiles))]
    public void Every_spacing_radius_and_type_literal_is_on_its_scale(string file)
    {
        XDocument xaml = XDocument.Load(RepositoryPaths.Source("Ag1.Desktop", file));
        var off = new List<string>();

        foreach ((string property, string value, string where) in Literals(xaml))
        {
            // The one named exception: a combo box's words are not inside its 1 px border as a button's are, so its padding is the
            // scale's 8 and that hairline, which starts them where a dropdown's start (the craft audit of 2026-12-11).
            if (value.StartsWith('{') || string.Equals(where, "Ag1SettingsComboPadding", StringComparison.Ordinal))
            {
                continue;
            }

            double[] parts = [.. value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(static part => double.Parse(part, CultureInfo.InvariantCulture))];
            bool onScale = property switch
            {
                "CornerRadius" => parts.All(Scales.IsRadius),
                "FontSize" => parts.All(Scales.IsTypeSize),
                _ => parts.All(Scales.IsSpacing),
            };
            if (!onScale)
            {
                off.Add($"{where}: {property}=\"{value}\"");
            }
        }

        Assert.Empty(off);
    }

    [Fact]
    public void The_scan_finds_literals_and_refuses_one_off_the_scale()
    {
        XDocument sample = XDocument.Parse("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Margin="4,8" Padding="6">
              <TextBlock FontSize="18" />
              <Border CornerRadius="10" />
              <Style><Setter Property="Margin" Value="12" /></Style>
              <CornerRadius x:Key="Ag1RadiusOdd">12</CornerRadius>
              <Thickness x:Key="MenuFlyoutItemThemePadding">11,8,11,9</Thickness>
              <Thickness x:Key="Ag1Hairline">1</Thickness>
              <x:Double x:Key="ControlContentThemeFontSize">18</x:Double>
              <x:Double x:Key="Ag1Space6">6</x:Double>
              <x:Double x:Key="Ag1RowHeight">30</x:Double>
            </Grid>
            """);

        Assert.Equal(
            ["Margin=4,8", "Padding=6", "FontSize=18", "CornerRadius=10", "Margin=12", "CornerRadius=12", "Padding=11,8,11,9", "FontSize=18", "Spacing=6"],
            Literals(sample).Select(static literal => literal.Property + "=" + literal.Value),
            StringComparer.Ordinal);
        Assert.False(Scales.IsSpacing(6));
        Assert.False(Scales.IsTypeSize(18) || Scales.IsTypeSize(13.5) || Scales.IsTypeSize(22));
        Assert.False(Scales.IsRadius(5));

        // v11 squares the radii and adds the 11 px label: 12, 16 and 20 are off the scale. Stage D softens it (the owner preferred
        // the picker and settings mockups): 10 for the composer, sheets, menus and the palette is on it now, and the switch's own
        // 7 and 9, round by design; nothing else between.
        Assert.False(Scales.IsRadius(12) || Scales.IsRadius(16) || Scales.IsRadius(20) || Scales.IsRadius(2) || Scales.IsRadius(3));
        Assert.True(Scales.IsRadius(10) && Scales.IsRadius(7) && Scales.IsRadius(9));
        Assert.True(Scales.IsSpacing(0) && Scales.IsSpacing(32) && Scales.IsRadius(0) && Scales.IsRadius(4) && Scales.IsRadius(8) && Scales.IsTypeSize(11) && Scales.IsTypeSize(14) && Scales.IsTypeSize(16) && Scales.IsTypeSize(24));
    }

    [Fact]
    public void The_fonts_are_the_bundled_Geist_files_with_the_system_fallbacks()
    {
        XDocument styles = XDocument.Load(RepositoryPaths.Source("Ag1.Desktop", "Themes", "Styles.xaml"));
        string[] families = [.. styles.Root!.Elements().Where(static element => string.Equals(element.Name.LocalName, "FontFamily", StringComparison.Ordinal)).Select(static element => element.Value)];

        // One file per family, named by the files' typographic family, so that Medium and SemiBold are drawn, not synthesised (D4).
        Assert.Equal(
            [
                "ms-appx:///Fonts/Geist-Regular.ttf#Geist, Segoe UI Variable Text, Segoe UI", "ms-appx:///Fonts/GeistMono-Regular.ttf#Geist Mono, Cascadia Mono, Consolas",
                "ms-appx:///Fonts/Geist-Medium.ttf#Geist, Segoe UI Variable Text, Segoe UI", "ms-appx:///Fonts/Geist-SemiBold.ttf#Geist, Segoe UI Variable Text, Segoe UI",
                "ms-appx:///Fonts/GeistMono-Medium.ttf#Geist Mono, Cascadia Mono, Consolas", "ms-appx:///Fonts/GeistMono-SemiBold.ttf#Geist Mono, Cascadia Mono, Consolas",
            ],
            families);
        Assert.All(["Geist-Regular.ttf", "Geist-Medium.ttf", "Geist-SemiBold.ttf", "GeistMono-Regular.ttf", "GeistMono-Medium.ttf", "GeistMono-SemiBold.ttf", "OFL.txt"], static file => Assert.True(File.Exists(RepositoryPaths.Source("Ag1.Desktop", "Fonts", file)), file));
    }

    /// <summary>Every scanned literal: an attribute of one of the properties, or a setter's value for one.</summary>
    private static IEnumerable<(string Property, string Value, string Where)> Literals(XDocument xaml)
    {
        foreach (XElement element in xaml.Descendants())
        {
            foreach (XAttribute attribute in element.Attributes().Where(static attribute => !attribute.IsNamespaceDeclaration && Scanned(attribute.Name.LocalName)))
            {
                yield return (attribute.Name.LocalName, attribute.Value, element.Name.LocalName);
            }

            if (string.Equals(element.Name.LocalName, "Setter", StringComparison.Ordinal) && (string?)element.Attribute("Property") is { } property && Scanned(property) && (string?)element.Attribute("Value") is { } value)
            {
                yield return (property, value, "Setter");
            }

            if (Resource(element) is { } resource)
            {
                yield return (resource, element.Value.Trim(), (string?)element.Attribute(Xaml + "Key") ?? element.Name.LocalName);
            }
        }
    }

    /// <summary>
    /// The scale a keyed resource is held to, by its kind and its key: every corner radius; a thickness that is a padding or a
    /// margin (a hairline is a border, not a space); a double that is a font size or one of the spacing tokens.
    /// </summary>
    private static string? Resource(XElement element)
    {
        string key = (string?)element.Attribute(Xaml + "Key") ?? string.Empty;
        return element.Name.LocalName switch
        {
            "CornerRadius" => "CornerRadius",
            "Thickness" when key.Contains("Padding", StringComparison.Ordinal) => "Padding",
            "Thickness" when key.Contains("Margin", StringComparison.Ordinal) => "Margin",
            "Double" when key.EndsWith("FontSize", StringComparison.Ordinal) => "FontSize",
            "Double" when key.StartsWith("Ag1Space", StringComparison.Ordinal) || key.EndsWith("Spacing", StringComparison.Ordinal) => "Spacing",
            _ => null,
        };
    }

    private static bool Scanned(string property) => SpacingProperties.Contains(property, StringComparer.Ordinal) || property is "CornerRadius" or "FontSize";
}
