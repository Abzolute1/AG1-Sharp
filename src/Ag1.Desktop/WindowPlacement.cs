using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Ag1.Desktop;

/// <summary>
/// The window's place on screen (D6). At first it is 1280 by 800 effective pixels, at the display's own scale, held to the
/// work area and centred on it; after that it is where the user left it, maximised or not, kept with the display
/// preferences when the window closes. A kept place whose display is gone, or that would hide the top bar, is not used.
/// </summary>
internal sealed class WindowPlacement
{
    /// <summary>The narrowest the window goes, in effective pixels.</summary>
    public const int MinimumWidth = 640;

    /// <summary>The shortest the window goes, in effective pixels.</summary>
    public const int MinimumHeight = 480;

    private readonly Window _window;
    private readonly DisplayPreferences _preferences;
    private RectInt32 _restored;
    private bool _maximized;

    private WindowPlacement(Window window, DisplayPreferences preferences)
    {
        _window = window;
        _preferences = preferences;
    }

    /// <summary>Places <paramref name="window"/>, and follows where it is moved from then on.</summary>
    public static WindowPlacement Apply(Window window, DisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(preferences);
        var placement = new WindowPlacement(window, preferences);
        placement.Place();
        window.AppWindow.Changed += placement.OnChanged;
        return placement;
    }

    /// <summary>Keeps where the window is now, for its next launch.</summary>
    public void Keep()
    {
        if (_restored.Width > 0 && _restored.Height > 0)
        {
            var place = new WindowPlace(_restored.X, _restored.Y, _restored.Width, _restored.Height, _maximized);
            if (place.IsKeepable)
            {
                _preferences.Window = place;
            }
        }
    }

    private void Place()
    {
        AppWindow app = _window.AppWindow;
        var window = new HWND(Microsoft.UI.Win32Interop.GetWindowFromWindowId(app.Id));
        double dpiScale = PInvoke.GetDpiForWindow(window) is var windowDpi and > 0 ? windowDpi / 96.0 : 1.0;
        HoldMinimum(grow: false);
        _preferences.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(DisplayPreferences.Appearance), StringComparison.Ordinal))
            {
                HoldMinimum(grow: true);
            }
        };

        if (_preferences.Window is { } kept && OnSomeDisplay(kept))
        {
            app.MoveAndResize(new RectInt32(kept.X, kept.Y, kept.Width, kept.Height));
            _restored = new RectInt32(kept.X, kept.Y, kept.Width, kept.Height);
            if (kept.Maximized)
            {
                // Maximised once it is first shown, so that nothing is drawn before its content is ready.
                _window.Activated += MaximiseOnce;
            }

            return;
        }

        DisplayArea area = DisplayArea.GetFromWindowId(app.Id, DisplayAreaFallback.Primary);
        (int x, int y, int width, int height) = WindowPlace.Centred(dpiScale, area.WorkArea.Width, area.WorkArea.Height);
        _restored = new RectInt32(area.WorkArea.X + x, area.WorkArea.Y + y, width, height);
        app.MoveAndResize(_restored);
    }

    /// <summary>
    /// The smallest window that still holds the top bar, the composer and a readable column; the panel and sidebar fold below it. It is
    /// measured in the interface's own pixels: a larger interface size (Settings → Appearance) asks for a larger window, so a page is never
    /// squeezed to a word or a letter a line (the craft audit of 2026-12-11 saw Settings at 150 per cent in a 640 px window). A window
    /// smaller than that when the size grows is grown to it, within its display's work area.
    /// </summary>
    private void HoldMinimum(bool grow)
    {
        AppWindow app = _window.AppWindow;
        if (app.Presenter is not OverlappedPresenter sized)
        {
            return;
        }

        var handle = new HWND(Microsoft.UI.Win32Interop.GetWindowFromWindowId(app.Id));
        double dpiScale = PInvoke.GetDpiForWindow(handle) is var windowDpi and > 0 ? windowDpi / 96.0 : 1.0;
        double factor = Math.Max(1.0, _preferences.Appearance.ScaleFactor);
        RectInt32 work = DisplayArea.GetFromWindowId(app.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min((int)Math.Round(MinimumWidth * dpiScale * factor), work.Width);
        int height = Math.Min((int)Math.Round(MinimumHeight * dpiScale * factor), work.Height);
        (sized.PreferredMinimumWidth, sized.PreferredMinimumHeight) = (width, height);
        if (grow && sized.State == OverlappedPresenterState.Restored && (app.Size.Width < width || app.Size.Height < height))
        {
            app.Resize(new SizeInt32(Math.Max(app.Size.Width, width), Math.Max(app.Size.Height, height)));
        }
    }

    private void MaximiseOnce(object sender, WindowActivatedEventArgs args)
    {
        _window.Activated -= MaximiseOnce;
        if (_window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private void OnChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!(args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange) || sender.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        _maximized = presenter.State == OverlappedPresenterState.Maximized;
        if (presenter.State == OverlappedPresenterState.Restored)
        {
            _restored = new RectInt32(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
        }
    }

    /// <summary>Whether <paramref name="kept"/> shows its top bar on one of the displays there are now.</summary>
    private static bool OnSomeDisplay(WindowPlace kept)
    {
        // By index: enumerating the list FindAll returns fails in the projection ("ClassFactory cannot supply requested class").
        IReadOnlyList<DisplayArea> areas = DisplayArea.FindAll();
        for (int index = 0; index < areas.Count; index++)
        {
            RectInt32 work = areas[index].WorkArea;
            if (kept.ShowsOn(work.X, work.Y, work.Width, work.Height))
            {
                return true;
            }
        }

        return false;
    }
}
