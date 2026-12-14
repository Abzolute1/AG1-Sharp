using System.ComponentModel;
using Ag1.Desktop.Presentation.Approvals;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.Core;
using VirtualKey = Windows.System.VirtualKey;

namespace Ag1.Desktop.Approvals;

/// <summary>
/// Shows the request in front of the approval desk as the v11 sheet (design spec §7.10; audit D12; stage D): drawn by the window
/// itself, in its own layer over everything it holds, anchored where the composer is and as wide as it, rising in 160 ms and leaving in
/// 100 ms. The window behind is dimmed and takes no input, but the conversation still scrolls under the wheel for context. It is modal
/// for the app: the keyboard stays in the sheet (Tab cycles in it), the window's shortcuts do not act (<see cref="IsOpen"/>), and nothing
/// the model wrote is drawn in it but as escaped values. A sheet is not a dialog, so back-to-back requests replace one another in place
/// and never meet WinUI's one-dialog-at-a-time limit. The rules it holds to are security behaviour:
/// - focus opens on Deny; Enter never approves, and does nothing; Alt+A approves, only once the request may be approved (rule 4);
/// - Escape, and the window's closing, deny (rule 4); the window waits for the denial to be sent;
/// - what has been inside the viewer is reported as its own offsets, the only way a field becomes read (rule 1);
/// - the time left is redrawn once a second against the Host's expiry, and at expiry Approve is off (rule 5).
/// </summary>
internal sealed class ApprovalPresenter
{
    /// <summary>How near its end a viewer counts as at its end: the rounding of layout, under two pixels (C41).</summary>
    private const double EndSlack = 1.5;

    private readonly ApprovalDesk _desk;
    private readonly Window _window;
    private readonly Grid _layer;
    private readonly Grid _scrim = new();
    private readonly Grid _host = new();
    private readonly Func<FrameworkElement?> _anchor;
    private readonly FrameworkElement _region;
    private readonly Func<ScrollViewer?> _transcript;
    private readonly DispatcherQueueTimer _timer;
    private ApprovalSheet? _sheet;
    private UIElement? _returnTo;
    private bool _windowClosing;
    private bool _leaving;

    public ApprovalPresenter(ApprovalDesk desk, Window window, Grid layer, FrameworkElement region, Func<FrameworkElement?> anchor, Func<ScrollViewer?> transcript)
    {
        _desk = desk;
        _window = window;
        _layer = layer;
        _region = region;
        _anchor = anchor;
        _transcript = transcript;
        // The dim is a fill at 68 % inside a layer that fades as a whole, so the fade never touches the fill's own opacity.
        _scrim.Children.Add(new Border { Background = (Brush)Application.Current.Resources["Ag1BackgroundBrush"], Opacity = 0.68 });
        _scrim.PointerWheelChanged += OnWheel;
        layer.Children.Add(_scrim);
        layer.Children.Add(_host);
        layer.Visibility = Visibility.Collapsed;
        layer.PreviewKeyDown += OnKey;
        layer.SizeChanged += (_, _) => Place();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => _sheet?.Request.Tick();
        desk.PropertyChanged += OnDesk;
        window.AppWindow.Closing += OnWindowClosing;
    }

    /// <summary>Whether the sheet is open: the window's own shortcuts then do nothing (rule 7).</summary>
    public bool IsOpen => _sheet is not null;

    private void OnDesk(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ApprovalDesk.Current) or nameof(ApprovalDesk.Position))
        {
            Show(_desk.Current);
        }
    }

    private void Show(ApprovalViewModel? request)
    {
        if (ReferenceEquals(_sheet?.Request, request))
        {
            _sheet?.SetPosition(_desk.Position);
            return;
        }

        if (_sheet is { } before)
        {
            before.Request.PropertyChanged -= OnRequest;
        }

        if (request is null)
        {
            Close();
            return;
        }

        bool opening = _sheet is null || _leaving;
        var sheet = new ApprovalSheet(request, _desk.Position);
        _sheet = sheet;
        request.PropertyChanged += OnRequest;
        sheet.Deny.Click += (_, _) => Faults.Run(() => _desk.DenyAsync(CancellationToken.None));
        sheet.Approve.Click += (_, _) => Faults.Run(() => _desk.ApproveAsync(CancellationToken.None));
        sheet.ForSession.Click += (_, _) => Faults.Run(() => _desk.ApproveForSessionAsync(CancellationToken.None));
        sheet.Scroller.ViewChanged += (_, _) => Viewed(sheet);
        sheet.Scroller.SizeChanged += (_, _) => Viewed(sheet);

        // Opening Details grows the content without scrolling or resizing the viewer: what it shows must count as read when it is
        // (found by the owner on 2026-12-01, plan revision 136).
        if (sheet.Scroller.Content is FrameworkElement body)
        {
            body.SizeChanged += (_, _) => Viewed(sheet);
        }

        foreach (FrameworkElement block in sheet.FieldBlocks)
        {
            block.SizeChanged += (_, _) => Viewed(sheet);
        }

        sheet.Root.Loaded += (_, _) =>
        {
            sheet.Deny.Focus(FocusState.Keyboard);
            Viewed(sheet);
        };
        _host.Children.Clear();
        _host.Children.Add(sheet.Root);
        sheet.Root.HorizontalAlignment = HorizontalAlignment.Left;
        sheet.Root.VerticalAlignment = VerticalAlignment.Bottom;
        _timer.Start();
        if (opening)
        {
            _leaving = false;
            _returnTo ??= FocusManager.GetFocusedElement(_layer.XamlRoot) as UIElement;
            _layer.Visibility = Visibility.Visible;
            Place();
            MotionMoves.Rise(sheet.Root, _scrim, 16);
        }
        else
        {
            Place();
        }
    }

    /// <summary>Lets the sheet go; the keyboard goes back where it was.</summary>
    private void Close()
    {
        _timer.Stop();
        if (_sheet is not { } sheet || _leaving)
        {
            _sheet = null;
            return;
        }

        _sheet = null;
        _leaving = true;
        MotionMoves.Sink(sheet.Root, _scrim, 12, () =>
        {
            if (!_leaving)
            {
                // Another request arrived while this one left.
                return;
            }

            _leaving = false;
            _host.Children.Clear();
            _layer.Visibility = Visibility.Collapsed;
            if (_returnTo is { XamlRoot: not null } back)
            {
                _ = back.Focus(FocusState.Programmatic);
            }

            _returnTo = null;
        });
    }

    /// <summary>Where the composer's card is, as wide as it, its foot on the card's; without one, at the foot of the main region.</summary>
    private void Place()
    {
        if (_sheet is not { } sheet || _layer.ActualHeight <= 0)
        {
            return;
        }

        Rect target;
        if (_anchor() is { ActualWidth: > 0 } card && Shown(card))
        {
            target = card.TransformToVisual(_layer).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
        }
        else
        {
            Rect region = _region.TransformToVisual(_layer).TransformBounds(new Rect(0, 0, _region.ActualWidth, _region.ActualHeight));
            double width = Math.Max(0, Math.Min(760, region.Width - 64));
            target = new Rect(region.X + ((region.Width - width) / 2), region.Bottom - 21, width, 1);
        }

        sheet.Root.Width = target.Width;
        sheet.Root.Margin = new Thickness(target.X, 0, 0, Math.Max(0, _layer.ActualHeight - target.Bottom));
        sheet.Root.MaxHeight = Math.Max(160, target.Bottom - 64);
    }

    private static bool Shown(FrameworkElement element)
    {
        for (DependencyObject? at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: Visibility.Collapsed })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A request's state changes on whatever thread its answer returned on; the sheet is redrawn on its own.</summary>
    private void OnRequest(object? sender, PropertyChangedEventArgs args) => _window.DispatcherQueue.TryEnqueue(() => _sheet?.Refresh());

    /// <summary>Enter never approves; Escape denies; Alt+A approves once it may (<see cref="SheetKeys"/>, rule 4).</summary>
    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        if (_sheet is not { } sheet)
        {
            return;
        }

        bool alt = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        bool control = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        switch (SheetKeys.Decide(args.Key.ToString(), alt, control, sheet.Request.CanApprove))
        {
            case SheetKey.Swallow:
                args.Handled = true;
                break;
            case SheetKey.Deny:
                args.Handled = true;
                Faults.Run(() => _desk.DenyAsync(CancellationToken.None));
                break;
            case SheetKey.Approve:
                args.Handled = true;
                Faults.Run(() => _desk.ApproveAsync(CancellationToken.None));
                break;
            case SheetKey.Open:
                args.Handled = true;
                sheet.Details.IsExpanded = !sheet.Details.IsExpanded;
                break;
            case SheetKey.None:
            default:
                break;
        }
    }

    /// <summary>The wheel over the dimmed window scrolls the conversation behind, for context; nothing else reaches it.</summary>
    private void OnWheel(object sender, PointerRoutedEventArgs args)
    {
        if (_transcript() is { } transcript)
        {
            int delta = args.GetCurrentPoint(_scrim).Properties.MouseWheelDelta;
            _ = transcript.ChangeView(null, Math.Max(0, transcript.VerticalOffset - delta), null, disableAnimation: false);
        }

        args.Handled = true;
    }

    /// <summary>The window's closing waits for the open request's denial to be sent, then closes (rule 4).</summary>
    private async void OnWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_windowClosing || _desk.Current is null)
        {
            return;
        }

        args.Cancel = true;
        _windowClosing = true;
        await _desk.DenyAsync(CancellationToken.None).ConfigureAwait(true);
        _window.Close();
    }

    /// <summary>Reports the viewport and each field's place in the viewer's content, in the viewer's own coordinates.</summary>
    private static void Viewed(ApprovalSheet sheet)
    {
        if (sheet.Scroller.Content is not UIElement content || sheet.Scroller.ViewportHeight <= 0)
        {
            return;
        }

        double top = sheet.Scroller.VerticalOffset;
        var fields = new List<(double Top, double Bottom)>(sheet.FieldBlocks.Count);
        foreach (FrameworkElement block in sheet.FieldBlocks)
        {
            Point at = block.TransformToVisual(content).TransformPoint(new Point(0, 0));
            fields.Add((at.Y, at.Y + block.ActualHeight));
        }

        // A viewer within a pixel and a half of its end cannot scroll that remainder: layout's rounding, not text (C41). It shows to
        // the end of its content.
        double bottom = sheet.Scroller.ScrollableHeight - top <= EndSlack ? Math.Max(top + sheet.Scroller.ViewportHeight, sheet.Scroller.ExtentHeight) : top + sheet.Scroller.ViewportHeight;
        sheet.Request.Viewed(top, bottom, fields);
        sheet.Refresh();
    }
}
