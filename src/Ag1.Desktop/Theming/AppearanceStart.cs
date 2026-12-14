using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace Ag1.Desktop.Theming;

/// <summary>
/// What Settings → Appearance sets that the app's styles take at start, before the first frame is drawn (2026-12-03): the interface and
/// code fonts in the theme's font keys, and the density's row heights in the list, menu and Settings row styles. It overrides only entries
/// the theme defines, and it does so in a dictionary of its own merged after the theme's: a view made afterwards finds the override first.
/// It never writes into the theme's dictionaries. They are loaded from files, Windows refuses a value set into such a dictionary ("Local
/// values are not allowed in resource dictionary with Source set"), and the refused write left the entry missing, so the window could not
/// load at all (the owner could not open the app on 2026-12-03 after choosing a density). Whatever goes wrong here, the window starts in the
/// design's own fonts and density. The fonts installed on this PC are read from Windows' list of font files.
/// </summary>
internal static class AppearanceStart
{
    private const string FontsKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

    /// <summary>The font families installed on this PC, for everyone and for this user, by name.</summary>
    public static IReadOnlyList<string> InstalledFonts()
    {
        var names = new List<string>();
        foreach (RegistryKey hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using RegistryKey? fonts = hive.OpenSubKey(FontsKey);
                names.AddRange(fonts?.GetValueNames() ?? []);
            }
            catch (Exception unreadable) when (unreadable is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Windows' own list could not be read: the bundled fonts are offered.
            }
        }

        return FontChoices.Families(names);
    }

    /// <summary>
    /// Puts <paramref name="appearance"/>'s fonts and density into the theme's dictionaries under <paramref name="resources"/>. A change the
    /// framework refuses is recorded and left out: the window then starts in the design's own fonts and density, never not at all.
    /// </summary>
    public static void Apply(ResourceDictionary resources, Appearance appearance, IReadOnlyList<string> installed)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(appearance);
        LiveAppearance.Set(appearance, installed);
        var overrides = new ResourceDictionary();
        try
        {
            Styles(resources, overrides, appearance);
            if (overrides.Count > 0)
            {
                resources.MergedDictionaries.Add(overrides);
            }
        }
        catch (Exception refused) when (refused is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException
            or KeyNotFoundException or Microsoft.UI.Xaml.Markup.XamlParseException)
        {
            // Nothing of the theme's was touched, so leaving the overrides out is all it takes to start as designed.
            resources.MergedDictionaries.Remove(overrides);
            Faults.Record(refused, "appearance at start");
        }
    }

    private static void Styles(ResourceDictionary resources, ResourceDictionary overrides, Appearance appearance)
    {
        if (!string.Equals(LiveAppearance.InterfaceFont, Appearance.DefaultInterfaceFont, StringComparison.Ordinal))
        {
            Replace(resources, overrides, "Ag1InterfaceFont", LiveAppearance.Interface(FontWeights.Normal));
            Replace(resources, overrides, "Ag1InterfaceFontMedium", LiveAppearance.Interface(FontWeights.Medium));
            Replace(resources, overrides, "Ag1InterfaceFontSemiBold", LiveAppearance.Interface(FontWeights.SemiBold));
            Replace(resources, overrides, "ContentControlThemeFontFamily", LiveAppearance.Interface(FontWeights.Normal));
            Replace(resources, overrides, "TextControlThemeFontFamily", LiveAppearance.Interface(FontWeights.Normal));
        }

        if (!string.Equals(LiveAppearance.CodeFont, Appearance.DefaultCodeFont, StringComparison.Ordinal))
        {
            Replace(resources, overrides, "Ag1CodeFont", LiveAppearance.Code(FontWeights.Normal));
            Replace(resources, overrides, "Ag1CodeFontMedium", LiveAppearance.Code(FontWeights.Medium));
            Replace(resources, overrides, "Ag1CodeFontSemiBold", LiveAppearance.Code(FontWeights.SemiBold));
        }

        if (appearance.Density != Density.Comfortable)
        {
            DensitySizes sizes = DensitySizes.Of(appearance.Density);
            Taller(resources, overrides, "Ag1RowButton", typeof(Button), FrameworkElement.HeightProperty, sizes.RowHeight);
            Taller(resources, overrides, "Ag1ListRow", typeof(ListViewItem), FrameworkElement.MinHeightProperty, sizes.RowHeight);
            Taller(resources, overrides, "Ag1SettingsNav", typeof(Button), FrameworkElement.HeightProperty, sizes.RowHeight);
            Taller(resources, overrides, "Ag1MenuRow", typeof(Button), FrameworkElement.HeightProperty, sizes.MenuRowHeight);
            Taller(resources, overrides, "Ag1SettingsRow", typeof(Button), FrameworkElement.HeightProperty, sizes.TallRowHeight);
        }
    }

    /// <summary>
    /// An override of the theme's style under <paramref name="key"/>: based on it, with <paramref name="property"/> set to
    /// <paramref name="value"/>. The theme's own entry is only read.
    /// </summary>
    private static void Taller(ResourceDictionary resources, ResourceDictionary overrides, string key, Type target, DependencyProperty property, double value)
    {
        if (Holder(resources, key) is { } holder && holder[key] is Style style)
        {
            var taller = new Style(target) { BasedOn = style };
            taller.Setters.Add(new Setter(property, value));
            overrides[key] = taller;
        }
    }

    /// <summary>An override of the theme's value under <paramref name="key"/>, only where the theme defines that key.</summary>
    private static void Replace(ResourceDictionary resources, ResourceDictionary overrides, string key, object value)
    {
        if (Holder(resources, key) is not null)
        {
            overrides[key] = value;
        }
    }

    /// <summary>The innermost dictionary that defines <paramref name="key"/>, the last merged one first; the theme defines each key once.</summary>
    private static ResourceDictionary? Holder(ResourceDictionary dictionary, string key)
    {
        for (int index = dictionary.MergedDictionaries.Count - 1; index >= 0; index--)
        {
            if (Holder(dictionary.MergedDictionaries[index], key) is { } found)
            {
                return found;
            }
        }

        return dictionary.ContainsKey(key) ? dictionary : null;
    }
}
