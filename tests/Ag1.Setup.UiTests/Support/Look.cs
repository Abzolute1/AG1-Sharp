using System.Globalization;

namespace Ag1.Setup.UiTests.Support;

/// <summary>A theme and a display scale the window is pictured in, and the folder its pictures go to: <c>artifacts/installer/dark-150</c>.</summary>
/// <param name="Theme"><c>dark</c> or <c>light</c>.</param>
/// <param name="Scale">1 or 1.5.</param>
internal sealed record Look(string Theme, double Scale)
{
    /// <summary>The look's name and folder: the theme, then the scale in percent.</summary>
    public string Name => string.Create(CultureInfo.InvariantCulture, $"{Theme}-{Scale * 100:0}");

    /// <summary>Where the picture <paramref name="name"/> of this look goes.</summary>
    public string Picture(string name) => Path.Combine(RigSandbox.Pictures, Name, name + ".png");

    /// <summary>The rig's settings for this look, and <paramref name="more"/>.</summary>
    public Dictionary<string, string> Settings(params (string Name, string Value)[] more)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["THEME"] = Theme,
            ["SCALE"] = Scale.ToString(CultureInfo.InvariantCulture),
        };
        foreach ((string name, string value) in more)
        {
            settings[name] = value;
        }

        return settings;
    }
}
