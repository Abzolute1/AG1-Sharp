using System.Globalization;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The languages dates, times and numbers may be written in (Settings → General, 2026-12-03): Windows' own, or one of a few the owner
/// picks; the words of the app stay English. Kept in <see cref="DisplayPreferences.Culture"/> and applied at the next start.
/// </summary>
public static class Cultures
{
    /// <summary>Each choice: its culture's name (empty for Windows' own) and its words.</summary>
    public static IReadOnlyList<(string Name, string Label)> All { get; } =
    [
        (string.Empty, "As Windows is set"),
        ("en-US", "English (United States)"),
        ("en-GB", "English (United Kingdom)"),
        ("nb-NO", "Norsk bokmål"),
        ("sv-SE", "Svenska"),
        ("da-DK", "Dansk"),
        ("de-DE", "Deutsch"),
        ("fr-FR", "Français"),
        ("es-ES", "Español"),
        ("ja-JP", "日本語"),
    ];

    /// <summary>Whether <paramref name="name"/> is one of the choices.</summary>
    public static bool Offered(string? name) => All.Any(choice => string.Equals(choice.Name, name, StringComparison.Ordinal));

    /// <summary>The culture <paramref name="name"/> stands for; null for Windows' own, a name not offered, or one this PC does not know.</summary>
    public static CultureInfo? Of(string? name)
    {
        if (name is not { Length: > 0 } || !Offered(name))
        {
            return null;
        }

        try
        {
            return CultureInfo.GetCultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>A date, a time and a number as <paramref name="culture"/> writes them: "3 Dec 2026, 13:20 · 1,234.5".</summary>
    public static string Sample(CultureInfo culture, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return at.ToString("d", culture) + ", " + at.ToString("t", culture) + " · " + 1234.5.ToString("N1", culture);
    }
}
