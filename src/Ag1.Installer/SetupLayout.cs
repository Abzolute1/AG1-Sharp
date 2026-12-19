using Ag1.Installer.Views;
using Ag1.Setup;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Ag1.Installer;

/// <summary>Window sizing, caption controls and change rows shared by setup and its layout sandbox.</summary>
internal static class SetupLayout
{
    private const double WindowWidth = 920;
    public const double WindowHeight = 600;

    /// <summary>The window's frame: AG1's icon, its size at the display's scale, centred, not resizable, the content in the title bar.</summary>
    public static void Chrome(Window owner, UIElement dragBar, double factor, bool sandbox)
    {
        AppWindow window = owner.AppWindow;
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icon))
        {
            window.SetIcon(icon);
        }

        window.Title = "AG1 Sharp Setup";
        owner.ExtendsContentIntoTitleBar = true;
        owner.SetTitleBar(dragBar);
        window.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        var presenter = OverlappedPresenter.Create();
        // The sandbox also measures a full-size window on a small test display.
        if (sandbox)
        {
            (presenter.PreferredMaximumWidth, presenter.PreferredMaximumHeight) = (2048, 1400);
        }

        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;

        // No title bar of Windows' own (the border and its shadow stay): the close button is the window's, drawn at its scale.
        presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        window.SetPresenter(presenter);

        // The client area is the window's size in device pixels at the display's own scale (per monitor, from GetDpiForWindow), so the
        // invisible resize borders Windows adds outside it do not take from the content.
        double scale = WindowDpi.ScaleOf(WinRT.Interop.WindowNative.GetWindowHandle(owner)) * factor;
        // On a display too small for it (a 1366 by 768 one at 125 %), the window takes the work area and its body scrolls.
        RectInt32 work = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        window.ResizeClient(new SizeInt32(Math.Min((int)Math.Round(WindowWidth * scale), work.Width - 16), Math.Min((int)Math.Round(WindowHeight * scale), work.Height - 16)));
        window.Move(new PointInt32(work.X + ((work.Width - window.Size.Width) / 2), work.Y + ((work.Height - window.Size.Height) / 2)));
    }

    public static Grid ChangeLine(string text, bool changed)
    {
        var mark = new StepMark { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        mark.Show(changed ? StepState.Done : StepState.Skipped);
        var words = new TextBlock { Style = (Style)Application.Current.Resources["SetupText"], Text = text };
        var line = new Grid { ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(words, 1);
        line.Children.Add(mark);
        line.Children.Add(words);
        return line;
    }
}
