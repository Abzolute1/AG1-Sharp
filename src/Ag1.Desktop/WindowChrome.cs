using Ag1.Desktop.Views;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Ag1.Desktop;

/// <summary>
/// The window's own title bar (plan revision 87, C32; v11): the content extends into it, the top bar drags the window, and the
/// caption buttons are the app's, 46 by 40 px in the bar's colours, since Windows' own come only 32 or 48 px tall. They and
/// the bar's other controls are passed through to the app, which asks Windows for the system command a click on Windows' own
/// would send, so that minimising, maximising and closing behave exactly as Windows' own do (closing asks the same questions).
/// The maximise button's region is Windows' own (NonClientRegionKind.Maximize), so hovering it opens the snap layouts flyout as Windows' own does.
/// </summary>
internal sealed class WindowChrome
{
    private const uint SystemCommand = 0x0112;
    private const nuint Minimise = 0xF020;
    private const nuint Maximise = 0xF030;
    private const nuint Restore = 0xF120;
    private const nuint Close = 0xF060;

    private readonly Window _window;
    private readonly TopBar _bar;
    private readonly InputNonClientPointerSource _input;
    private readonly Action? _entered;

    private WindowChrome(Window window, TopBar bar, Action? entered)
    {
        _window = window;
        _bar = bar;
        _entered = entered;
        _input = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
    }

    /// <summary>The app's icon beside the executable, every size from 16 to 256 px: the title bar's, the taskbar's and Alt+Tab's.</summary>
    public static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");

    /// <summary>
    /// Makes <paramref name="bar"/> the title bar of <paramref name="window"/>, with its caption buttons and the app's icon;
    /// <paramref name="entered"/> runs whenever the pointer enters the part of the bar Windows handles, so that the views under it can put
    /// down a hover they were never told had ended.
    /// </summary>
    public static void Apply(Window window, TopBar bar, Action? entered = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(bar);
        if (File.Exists(IconPath))
        {
            // Windows picks the size each place needs from the file: 16 and 32 px for the small icon, 32 to 256 for the large one.
            window.AppWindow.SetIcon(IconPath);
        }

        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(bar.DragBar);
        window.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        new WindowChrome(window, bar, entered).Start();
    }

    private bool Maximised => _window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

    private void Start()
    {
        _bar.DragBar.SizeChanged += (_, _) => Place();
        foreach (FrameworkElement part in _bar.Interactive)
        {
            part.SizeChanged += (_, _) => Place();
        }

        _input.PointerEntered += (_, args) =>
        {
            Follow(args, "PointerOver");
            _entered?.Invoke();
        };
        _input.PointerExited += (_, args) => Follow(args, "Normal");
        _input.PointerPressed += (_, args) => Follow(args, "Pressed");
        _input.PointerReleased += (_, args) => Follow(args, "Normal");
        _bar.MinimizeButton.Click += (_, _) => Command(Minimise);
        _bar.MaximizeButton.Click += (_, _) => Command(Maximised ? Restore : Maximise);
        _bar.CloseButton.Click += (_, _) => Command(Close);
        _window.AppWindow.Changed += (_, change) =>
        {
            if (change.DidPresenterChange || change.DidSizeChange)
            {
                ShowMaximised();
            }
        };

        ShowMaximised();
    }

    /// <summary>Tells Windows where the bar's controls and the caption buttons are, in physical pixels: they are the app's to press.</summary>
    private void Place()
    {
        if (_bar.XamlRoot is not { } root)
        {
            return;
        }

        double scale = root.RasterizationScale;
        FrameworkElement[] passed = [.. _bar.Interactive.Where(part => !ReferenceEquals(part, _bar.Captions)), _bar.MinimizeButton, _bar.CloseButton];
        _input.SetRegionRects(NonClientRegionKind.Passthrough, [.. passed.Select(part => Bounds(part, scale))]);

        // The maximise button is Windows' own to Windows: hovering it opens the snap layouts flyout, and a click maximises or restores.
        _input.SetRegionRects(NonClientRegionKind.Maximize, [Bounds(_bar.MaximizeButton, scale)]);
    }

    /// <summary>The maximise button takes no pointer of its own while Windows owns its region: its hover and press are shown from Windows' events.</summary>
    private void Follow(NonClientPointerEventArgs args, string state)
    {
        if (args.RegionKind == NonClientRegionKind.Maximize)
        {
            _ = VisualStateManager.GoToState(_bar.MaximizeButton, state, useTransitions: true);
        }
    }

    private void ShowMaximised()
    {
        bool maximised = Maximised;
        _bar.MaximizeGlyph.Visibility = maximised ? Visibility.Collapsed : Visibility.Visible;
        _bar.RestoreGlyph.Visibility = maximised ? Visibility.Visible : Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_bar.MaximizeButton, maximised ? "Restore" : "Maximize");
    }

    private void Command(nuint command)
    {
        var handle = new HWND(Microsoft.UI.Win32Interop.GetWindowFromWindowId(_window.AppWindow.Id));
        _ = PInvoke.PostMessage(handle, SystemCommand, new WPARAM(command), new LPARAM(0));
    }


    private static RectInt32 Bounds(FrameworkElement element, double scale)
    {
        Windows.Foundation.Rect bounds = element.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
        return new RectInt32((int)Math.Round(bounds.X * scale), (int)Math.Round(bounds.Y * scale), (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale));
    }
}
