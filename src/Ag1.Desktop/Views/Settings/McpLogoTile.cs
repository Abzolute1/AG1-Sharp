using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// The 32 px mark at the start of an MCP server's row (D-P8-56): its initials on the button's fill until its logo arrives, then the logo
/// in the same tile, so that nothing moves. A logo with a clear ground sits 24 px on a light backing (<c>Ag1SettingsLogoTile</c>), so
/// that a dark logo stays visible; a logo that fills its square fills the tile, its corners rounded as the tile's. The pixels are the
/// Host's, already decoded: nothing here decodes an image from the network.
/// </summary>
internal static class McpLogoTile
{
    private const double Inset = 24;

    /// <summary>A tile showing <paramref name="initials"/>, or <paramref name="logo"/> when it has arrived.</summary>
    public static Border Make(string initials, CatalogLogo? logo)
    {
        var tile = new Border { Style = SettingsParts.Style("Ag1SettingsTile"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(tile, AccessibilityView.Raw);
        Show(tile, initials, logo);
        return tile;
    }

    /// <summary>Shows <paramref name="logo"/> in <paramref name="tile"/>, or the initials while there is none.</summary>
    public static void Show(Border tile, string initials, CatalogLogo? logo)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (logo is null)
        {
            tile.Style = SettingsParts.Style("Ag1SettingsTile");
            tile.ClearValue(Border.BackgroundProperty);
            tile.Child = new TextBlock { Text = initials, Style = SettingsParts.Style("Ag1TextLabel"), Foreground = SettingsParts.Brush("Ag1ForegroundBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CharacterSpacing = 0 };
            tile.Tag = null;
            return;
        }

        if (ReferenceEquals(tile.Tag, logo))
        {
            return;
        }

        WriteableBitmap bitmap = Bitmap(logo);
        if (logo.FillsSquare)
        {
            tile.Style = SettingsParts.Style("Ag1SettingsTile");
            tile.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
            tile.Child = null;
        }
        else
        {
            tile.Style = SettingsParts.Style("Ag1SettingsLogoTile");
            tile.ClearValue(Border.BackgroundProperty);
            tile.Child = new Image { Source = bitmap, Width = Inset, Height = Inset, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        tile.Tag = logo;
    }

    /// <summary>The colour scheme a logo is asked for: the one <paramref name="element"/> is drawn in.</summary>
    public static string ThemeOf(FrameworkElement element) =>
        element?.ActualTheme == ElementTheme.Light ? McpCatalogThemes.Light : McpCatalogThemes.Dark;

    private static WriteableBitmap Bitmap(CatalogLogo logo)
    {
        var bitmap = new WriteableBitmap(logo.Size, logo.Size);
        using (Stream pixels = bitmap.PixelBuffer.AsStream())
        {
            pixels.Write(logo.Pixels.Span);
        }

        bitmap.Invalidate();
        return bitmap;
    }
}
