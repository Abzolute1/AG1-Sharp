namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The fonts Settings → Appearance offers (2026-12-03): the bundled Geist families first, then the families installed on this PC, read
/// from the names Windows lists its font files by ("Cascadia Code Bold (TrueType)", "Cambria &amp; Cambria Math (TrueType)") with the
/// weight and style words taken off; and the family a chosen font stands for now, the bundled one when the chosen one is no longer
/// installed.
/// </summary>
public static class FontChoices
{
    private static readonly string[] StyleWords =
    [
        "Regular", "Bold", "Italic", "Oblique", "Light", "Semilight", "SemiLight", "Semibold", "SemiBold", "Demibold", "DemiBold", "Black",
        "Heavy", "Medium", "Thin", "ExtraLight", "UltraLight", "ExtraBold", "UltraBold", "Book",
    ];

    /// <summary>The families of the font files Windows lists by <paramref name="names"/>, each once, in order of name.</summary>
    public static IReadOnlyList<string> Families(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var families = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            int kind = name.LastIndexOf(" (", StringComparison.Ordinal);
            if (kind <= 0 || !(name.EndsWith("(TrueType)", StringComparison.OrdinalIgnoreCase) || name.EndsWith("(OpenType)", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (string part in name[..kind].Split(" & ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string family = Plain(part);
                if (family.Length > 0 && string.Equals(Appearance.FontOr(family, string.Empty), family, StringComparison.Ordinal))
                {
                    families.Add(family);
                }
            }
        }

        return [.. families];
    }

    /// <summary>The interface fonts to choose from: Geist, then <paramref name="installed"/>, then <paramref name="chosen"/> when it is neither.</summary>
    public static IReadOnlyList<string> Interface(IReadOnlyList<string> installed, string chosen) => Offered(Appearance.DefaultInterfaceFont, installed, chosen);

    /// <summary>The code fonts to choose from: Geist Mono, then <paramref name="installed"/>, then <paramref name="chosen"/> when it is neither.</summary>
    public static IReadOnlyList<string> Code(IReadOnlyList<string> installed, string chosen) => Offered(Appearance.DefaultCodeFont, installed, chosen);

    /// <summary>
    /// The family <paramref name="chosen"/> stands for on this PC: itself when it is the bundled <paramref name="bundled"/> or installed,
    /// else the bundled one (a font that was uninstalled falls back rather than leaving the window in Windows' default).
    /// </summary>
    public static string Resolve(string chosen, string bundled, IReadOnlyCollection<string> installed)
    {
        ArgumentNullException.ThrowIfNull(installed);
        return string.Equals(chosen, bundled, StringComparison.OrdinalIgnoreCase) || installed.Contains(chosen, StringComparer.OrdinalIgnoreCase) ? chosen : bundled;
    }

    private static List<string> Offered(string bundled, IReadOnlyList<string> installed, string chosen)
    {
        ArgumentNullException.ThrowIfNull(installed);
        List<string> offered = [bundled, .. installed.Where(family => !string.Equals(family, bundled, StringComparison.OrdinalIgnoreCase))];
        if (!offered.Contains(chosen, StringComparer.OrdinalIgnoreCase))
        {
            offered.Add(chosen);
        }

        return offered;
    }

    /// <summary>A file's name without its weight and style words: "Cascadia Code Bold Italic" is "Cascadia Code".</summary>
    private static string Plain(string name)
    {
        List<string> words = [.. name.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
        while (words.Count > 1 && StyleWords.Contains(words[^1], StringComparer.OrdinalIgnoreCase))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(' ', words);
    }
}
