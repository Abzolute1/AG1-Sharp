using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace Ag1.Desktop.Theming;

/// <summary>
/// The appearance in force (Settings → Appearance, 2026-12-03), for what is drawn in code: the fonts by weight, the density's measures,
/// and an event when any of it changes, so that what follows it live (the conversation's text, the preview, Settings' rows) can. Set at
/// start before the first frame and by the window whenever the owner changes a setting; read on the UI thread.
/// </summary>
internal static class LiveAppearance
{
    private static readonly Dictionary<string, FontFamily> Families = new(StringComparer.Ordinal);

    /// <summary>The appearance in force.</summary>
    public static Appearance Current { get; private set; } = Appearance.Default;

    /// <summary>The interface font in force on this PC: the chosen one, or Geist when the chosen one is no longer installed.</summary>
    public static string InterfaceFont { get; private set; } = Appearance.DefaultInterfaceFont;

    /// <summary>The code font in force on this PC: the chosen one, or Geist Mono when the chosen one is no longer installed.</summary>
    public static string CodeFont { get; private set; } = Appearance.DefaultCodeFont;

    /// <summary>The font families installed on this PC, read once at start; empty until then.</summary>
    public static IReadOnlyList<string> Installed { get; private set; } = [];

    /// <summary>The density's measures.</summary>
    public static DensitySizes Sizes => DensitySizes.Of(Current.Density);

    /// <summary>Raised after <see cref="Current"/> changed.</summary>
    public static event EventHandler? Changed;

    /// <summary>Puts <paramref name="appearance"/> in force, its fonts resolved against the fonts installed on this PC.</summary>
    public static void Set(Appearance appearance) => Set(appearance, Installed);

    /// <summary>Puts <paramref name="appearance"/> in force, its fonts resolved against <paramref name="installed"/>, which are kept.</summary>
    public static void Set(Appearance appearance, IReadOnlyList<string> installed)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(installed);
        Installed = installed;
        string interfaceFont = FontChoices.Resolve(appearance.InterfaceFont, Appearance.DefaultInterfaceFont, installed);
        string codeFont = FontChoices.Resolve(appearance.CodeFont, Appearance.DefaultCodeFont, installed);
        if (appearance == Current && string.Equals(interfaceFont, InterfaceFont, StringComparison.Ordinal) && string.Equals(codeFont, CodeFont, StringComparison.Ordinal))
        {
            return;
        }

        Current = appearance;
        InterfaceFont = interfaceFont;
        CodeFont = codeFont;
        Motion.Reduced = appearance.ReduceMotion;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>The interface font at <paramref name="weight"/>: Geist's own file of that weight, or the installed family.</summary>
    public static FontFamily Interface(FontWeight weight) => Family(InterfaceFont, Appearance.DefaultInterfaceFont, "Geist", weight, InterfaceFallbacks);

    /// <summary>The code font at <paramref name="weight"/>: Geist Mono's own file of that weight, or the installed family.</summary>
    public static FontFamily Code(FontWeight weight) => Family(CodeFont, Appearance.DefaultCodeFont, "GeistMono", weight, CodeFallbacks);

    /// <summary>The fallbacks after the interface font: Windows' own.</summary>
    public const string InterfaceFallbacks = "Segoe UI Variable Text, Segoe UI";

    /// <summary>The fallbacks after the code font: Windows' own monospaced faces.</summary>
    public const string CodeFallbacks = "Cascadia Mono, Consolas";

    /// <summary>
    /// The family <paramref name="name"/> stands for at <paramref name="weight"/>: for the bundled one its own file of that weight (Medium
    /// and SemiBold are drawn, never synthesised: D4), for an installed one the family by its name with Windows' fallbacks.
    /// </summary>
    public static FontFamily Family(string name, string bundled, string file, FontWeight weight, string fallbacks)
    {
        string suffix = weight.Weight >= FontWeights.SemiBold.Weight ? "SemiBold" : weight.Weight >= FontWeights.Medium.Weight ? "Medium" : "Regular";
        string source = string.Equals(name, bundled, StringComparison.Ordinal)
            ? "ms-appx:///Fonts/" + file + "-" + suffix + ".ttf#" + bundled + ", " + fallbacks
            : name + ", " + fallbacks;
        if (!Families.TryGetValue(source, out FontFamily? family))
        {
            family = new FontFamily(source);
            Families[source] = family;
        }

        return family;
    }
}
