using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;

namespace Ag1.Installer.Views;

/// <summary>
/// The theme's resources for what is drawn in code (the step marks and the art), looked up in the dictionary of the theme the element
/// is shown in: a contrast theme's under High Contrast, else dark's or light's, as the element's own theme says.
/// </summary>
internal static class Palette
{
    private static readonly AccessibilitySettings Accessibility = new();

    /// <summary>Whether a Windows contrast theme is on.</summary>
    public static bool HighContrast => Accessibility.HighContrast;

    /// <summary>The resource <paramref name="key"/> of the theme <paramref name="element"/> is shown in.</summary>
    public static object Of(FrameworkElement element, string key)
    {
        ArgumentNullException.ThrowIfNull(element);
        string theme = HighContrast ? "HighContrast" : element.ActualTheme == ElementTheme.Light ? "Light" : "Default";
        foreach (ResourceDictionary dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(theme, out object? found) && found is ResourceDictionary themed && themed.TryGetValue(key, out object? value))
            {
                return value;
            }
        }

        throw new KeyNotFoundException($"The theme {theme} has no resource {key}.");
    }
}
