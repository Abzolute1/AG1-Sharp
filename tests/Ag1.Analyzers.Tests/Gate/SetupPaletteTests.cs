using System.Globalization;
using System.Xml.Linq;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>Read the same resources that ship. Even secondary text and pressed buttons must stay legible.</summary>
public sealed class SetupPaletteTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("Default")]
    [InlineData("Light")]
    public void Installer_text_and_status_marks_have_contrast_on_their_actual_surfaces(string theme)
    {
        Dictionary<string, string> palette = Brushes(theme);

        void Check(string ink, string surface, double minimum = 4.5)
        {
            double a = Luminance(palette["Setup" + ink + "Brush"]);
            double b = Luminance(palette["Setup" + surface + "Brush"]);
            double ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            Assert.True(ratio >= minimum, string.Create(CultureInfo.InvariantCulture, $"{theme} {ink} on {surface} has contrast {ratio:F2}, below {minimum}."));
        }

        foreach (string ink in new[] { "Foreground", "Muted", "Subtle", "Accent", "Destructive" })
        {
            Check(ink, "Background");
        }

        foreach (string fill in new[] { "Primary", "PrimaryHover", "PrimaryPressed" })
        {
            Check("OnPrimary", fill);
        }

        Check("Foreground", "Control");
        Check("OnControlHover", "ControlHover");
        Check("OnControlHover", "ControlPressed");
        Check("Warning", "WarningFill");
        Check("Muted", "WarningFill");
        Check("Foreground", "ErrorFill");
        Check("Disabled", "DisabledFill");
        Check("Accent", "Border", 3);
        Check("Success", "Background", 3);
        Check("Faint", "Background", 3);
        Check("Focus", "Background", 3);
    }

    [Fact]
    public void Every_brush_has_a_windows_contrast_theme_equivalent()
    {
        Dictionary<string, string> system = Brushes("HighContrast");
        Assert.Equal(Brushes("Default").Keys.Order(StringComparer.Ordinal), system.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Brushes("Light").Keys.Order(StringComparer.Ordinal), system.Keys.Order(StringComparer.Ordinal));
        Assert.All(system.Values, static colour => Assert.True(string.Equals(colour, "Transparent", StringComparison.Ordinal)
            || colour.StartsWith("{ThemeResource SystemColor", StringComparison.Ordinal), colour));
    }

    private static Dictionary<string, string> Brushes(string theme)
    {
        XDocument document = XDocument.Load(Path.Combine(RepositoryRoot.Path, "src", "Ag1.Installer", "Themes", "Setup.xaml"));
        XElement dictionary = document.Descendants().Single(element => string.Equals((string?)element.Attribute(Xaml + "Key"), theme, StringComparison.Ordinal));
        return dictionary.Elements().Where(static element => string.Equals(element.Name.LocalName, "SolidColorBrush", StringComparison.Ordinal))
            .ToDictionary(static element => element.Attribute(Xaml + "Key")!.Value, static element => element.Attribute("Color")!.Value, StringComparer.Ordinal);
    }

    private static double Luminance(string colour)
    {
        Assert.Matches("^#[0-9a-fA-F]{6}$", colour);
        double Channel(int index)
        {
            double channel = int.Parse(colour.AsSpan(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }
}
