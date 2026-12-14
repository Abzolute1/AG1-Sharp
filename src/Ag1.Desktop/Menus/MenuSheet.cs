using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Menus;

/// <summary>
/// One of the app's small menus (v11, stage D): a flyout of one small column opening from its chip under the composer, inside the
/// window. Its first page is made each time it opens; a row can swap in another page in place (the effort popover, More models),
/// and Left or Backspace returns to the first. Up and Down move between rows and wrap, Home and End go to the ends (<see cref="KeySteps"/>);
/// Escape closes it, and the keyboard goes back to the chip. It rises 4 px into place in 167 ms and fades out in 83 ms through <see cref="Motion"/>.
/// </summary>
internal sealed class MenuSheet
{
    /// <summary>The model menu's width inside its hairline and inset: 252 px outside, as the approved design.</summary>
    public const double Narrow = 242;

    /// <summary>The access menu's width inside its hairline and inset, for one line of what each level does.</summary>
    public const double Wide = 290;

    private static Style? _presenter;

    private readonly Flyout _flyout;
    private readonly Button _chip;
    private readonly FrameworkElement _anchor;
    private readonly Grid _frame;
    private readonly Func<FrameworkElement> _first;
    private bool _onFirst = true;
    private bool _leaving;

    // Whether the last thing that moved the menu was the pointer: its first row then takes the focus without a keyboard ring.
    private bool _pointer;

    public MenuSheet(Button chip, FrameworkElement anchor, FlyoutPlacementMode placement, double width, Func<FrameworkElement> first)
    {
        _chip = chip;
        _anchor = anchor;
        _flyout = new Flyout { Placement = placement, ShouldConstrainToRootBounds = true };
        _frame = new Grid { Width = width };
        _first = first;
        Flyout flyout = _flyout;
        chip.Click += (_, _) => Open();
        flyout.FlyoutPresenterStyle = Presenter();
        flyout.AreOpenCloseAnimationsEnabled = false;
        // The interface size reaches the menu too (Settings → Appearance): its rows are drawn at the window's scale.
        var scaled = new Theming.ScaleHost();
        scaled.Children.Add(_frame);
        flyout.Content = scaled;
        flyout.Opening += (_, _) =>
        {
            scaled.Factor = Theming.LiveAppearance.Current.ScaleFactor;
            Put(_first());
            _onFirst = true;
            _chip.Background = (Brush)Application.Current.Resources["Ag1MutedBrush"];
        };
        flyout.Opened += (_, _) =>
        {
            Motion.MenuIn(_frame, 4);
            FocusFirst();
            Opened?.Invoke();
        };
        flyout.Closing += OnClosing;
        flyout.Closed += (_, _) =>
        {
            _leaving = false;
            _chip.Background = (Brush)Application.Current.Resources["Ag1TransparentBrush"];
        };
        _frame.KeyDown += OnKey;
        PointerEventHandler pointed = (_, _) => _pointer = true;
        chip.AddHandler(UIElement.PointerPressedEvent, pointed, handledEventsToo: true);
        _frame.AddHandler(UIElement.PointerPressedEvent, pointed, handledEventsToo: true);
        chip.PreviewKeyDown += (_, _) => _pointer = false;
    }

    /// <summary>A key the menu's owner reads before the menu's own: a number key; true when it took it.</summary>
    public Func<string, bool>? OwnKeys { get; set; }

    /// <summary>Whether the menu is open.</summary>
    public bool IsOpen => _flyout.IsOpen;

    /// <summary>The menu opened; its owner reads again what it offers.</summary>
    public Action? Opened { get; set; }

    /// <summary>
    /// Opens the menu from its chip, with the keyboard in it: above the composer's card, 8 px clear of it, its edge on the card's.
    /// </summary>
    public void Open()
    {
        if (!_flyout.IsOpen)
        {
            _flyout.ShowAt(_anchor, new FlyoutShowOptions { ShowMode = FlyoutShowMode.Standard, Placement = _flyout.Placement });
        }
    }

    /// <summary>Closes the menu, then runs <paramref name="then"/>.</summary>
    public void Close(Action? then = null)
    {
        if (!_flyout.IsOpen)
        {
            then?.Invoke();
            return;
        }

        _flyout.Hide();
        then?.Invoke();
    }

    /// <summary>Makes the first page again where it is open, keeping the keyboard on the row it was on.</summary>
    public void Rebuild()
    {
        if (_flyout.IsOpen && _onFirst)
        {
            int at = Rows().FindIndex(static row => row.FocusState != FocusState.Unfocused);
            Put(_first());
            List<MenuRow> rows = Rows();
            if (at >= 0 && at < rows.Count)
            {
                rows[at].Focus(FocusState.Programmatic);
            }
        }
    }

    /// <summary>Swaps <paramref name="page"/> in, in place of the first page; Left or Backspace returns.</summary>
    public void Push(FrameworkElement page)
    {
        Put(page);
        _onFirst = false;
        FocusFirst();
    }

    /// <summary>Returns to the first page, made again.</summary>
    public void Pop()
    {
        Put(_first());
        _onFirst = true;
        FocusFirst();
    }

    /// <summary>
    /// The menu surface without its 400 px cap: the frame sets the menu's width, and at a large interface size the scaled frame is wider
    /// than the cap (the access menu, 290 px at 150 %, is 445), which clipped its rows on the right and its last rows below (the craft
    /// audit of 2026-12-11).
    /// </summary>
    private static Style Presenter()
    {
        if (_presenter is { } made)
        {
            return made;
        }

        made = new Style(typeof(FlyoutPresenter)) { BasedOn = (Style)Application.Current.Resources["Ag1MenuPresenter"] };
        made.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, double.PositiveInfinity));
        _presenter = made;
        return made;
    }

    private void Put(FrameworkElement page)
    {
        _frame.Children.Clear();
        _frame.Children.Add(page);
    }

    /// <summary>How a page's first stop takes the focus: as the pointer's when the pointer opened it, so no keyboard ring is drawn.</summary>
    private FocusState Arrival => _pointer ? FocusState.Pointer : FocusState.Programmatic;

    private void FocusFirst()
    {
        if (_frame.Children.FirstOrDefault() is not FrameworkElement page)
        {
            return;
        }

        // The page's own first stop, such as the slider; else its chosen row; else its first.
        if (page.Tag is Control own)
        {
            own.Focus(Arrival);
            return;
        }

        List<MenuRow> rows = Rows();
        MenuRow? chosen = rows.Find(static row => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(row).EndsWith(", chosen", StringComparison.Ordinal));
        (chosen ?? rows.FirstOrDefault())?.Focus(Arrival);
    }

    private List<MenuRow> Rows() =>
        _frame.Children.FirstOrDefault() is Panel page ? [.. page.Children.OfType<MenuRow>().Where(static row => row.IsEnabled && row.Visibility == Visibility.Visible)] : [];

    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        _pointer = false;
        string key = args.Key.ToString();
        if (_onFirst && OwnKeys?.Invoke(key) == true)
        {
            args.Handled = true;
            return;
        }

        bool onRow = args.OriginalSource is MenuRow;
        if (!_onFirst && (key is "Back" || (key is "Left" && onRow)))
        {
            Pop();
            args.Handled = true;
            return;
        }

        if (key is "Right" && args.OriginalSource is MenuRow { OpensPage: true } opener)
        {
            opener.Run?.Invoke();
            args.Handled = true;
            return;
        }

        List<MenuRow> rows = Rows();
        if (!onRow || rows.Count == 0)
        {
            return;
        }

        int at = rows.FindIndex(row => ReferenceEquals(row, args.OriginalSource));
        if (KeySteps.MenuMove(at, rows.Count, key) is int next)
        {
            rows[next].Focus(FocusState.Keyboard);
            args.Handled = true;
        }
    }

    /// <summary>Closing fades the menu out first, unless motion is off; then it closes.</summary>
    private void OnClosing(FlyoutBase sender, FlyoutBaseClosingEventArgs args)
    {
        if (_leaving || !Motion.Enabled)
        {
            return;
        }

        args.Cancel = true;
        _leaving = true;
        Motion.MenuOut(_frame, () => _flyout.Hide());
    }
}
