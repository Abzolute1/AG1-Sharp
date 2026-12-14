using Ag1.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop;

/// <summary>
/// Where the command palette lives (v11, stage C): a light-dismiss popup inside the window, made the first time it is asked for,
/// centred on the window near its top. It opens in 120 ms and closes in 80 ms, at once when Windows' animation effects are off,
/// and gives the keyboard back to whatever had it before; a chosen command runs once it has.
/// </summary>
internal sealed class PaletteHost
{
    private const double Width = 560;
    private readonly FrameworkElement _root;
    private readonly ShellContext _context;
    private readonly Func<(string Model, string Access)> _labels;
    private Popup? _popup;
    private CommandPalette? _palette;
    private DependencyObject? _returnTo;
    private FocusState _returnHow;
    private bool _closing;

    public PaletteHost(FrameworkElement root, ShellContext context, Func<(string Model, string Access)> labels)
    {
        _root = root;
        _context = context;
        _labels = labels;
        root.SizeChanged += (_, _) => Place();
    }

    /// <summary>Whether the palette is open.</summary>
    public bool IsOpen => _popup is { IsOpen: true };

    /// <summary>Opens the palette, or closes it when it is open.</summary>
    public void Toggle()
    {
        if (IsOpen)
        {
            Close(then: null);
            return;
        }

        (CommandPalette palette, Popup popup) = Made();
        _returnTo = FocusManager.GetFocusedElement(_root.XamlRoot) as DependencyObject;
        _returnHow = _returnTo is UIElement { FocusState: not FocusState.Unfocused } focused ? focused.FocusState : FocusState.Programmatic;
        (string model, string access) = _labels();
        // The sessions the sidebar lists: a chat with no message yet is New session's to open again, not a result of its own.
        palette.Open([.. _context.Shell.Sessions.Where(static session => session.IsListed)], PaletteCommands.For(_context, model, access));
        Place();
        popup.IsOpen = true;
        Motion.Drop(palette.Sheet, -8);
        palette.FocusSearch();
    }

    private (CommandPalette Palette, Popup Popup) Made()
    {
        if (_palette is { } palette && _popup is { } popup)
        {
            return (palette, popup);
        }

        palette = new CommandPalette();
        popup = new Popup
        {
            Child = palette,
            XamlRoot = _root.XamlRoot,
            IsLightDismissEnabled = true,
            ShouldConstrainToRootBounds = true,
        };
        palette.Chosen = entry => Close(() => PaletteCommands.Run(entry, _context));
        palette.Dismissed = () => Close(then: null);

        // A click outside closes it at once; the keyboard still goes back where it was.
        popup.Closed += (_, _) =>
        {
            if (!_closing)
            {
                GiveBack();
            }
        };
        _palette = palette;
        _popup = popup;
        return (palette, popup);
    }

    /// <summary>Closes the palette, gives the keyboard back, then runs <paramref name="then"/>.</summary>
    private void Close(Action? then)
    {
        if (_popup is not { IsOpen: true } popup || _palette is not { } palette || _closing)
        {
            return;
        }

        _closing = true;
        Motion.FadeOut(palette.Sheet, () =>
        {
            popup.IsOpen = false;
            _closing = false;
            GiveBack();
            then?.Invoke();
        });
    }

    private void GiveBack()
    {
        if (_returnTo is UIElement element && element.XamlRoot is not null)
        {
            _ = element.Focus(_returnHow == FocusState.Unfocused ? FocusState.Programmatic : _returnHow);
        }

        _returnTo = null;
    }

    /// <summary>Centred on the window, a little below the top bar; narrower in a narrow window.</summary>
    private void Place()
    {
        if (_popup is not { } popup || _palette is not { } palette)
        {
            return;
        }

        double width = Math.Min(Width, Math.Max(0, _root.ActualWidth - 32));
        palette.Sheet.Width = width;
        popup.HorizontalOffset = Math.Max(16, (_root.ActualWidth - width) / 2);
        popup.VerticalOffset = Math.Clamp(_root.ActualHeight * 0.14, 56, 120);
    }
}
