using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Ag1.Desktop;

/// <summary>
/// The session panel's resize handle (plan revision 87, design notes C32), drawn by the app so that no
/// package is added. A drag follows the pointer one to one; a double-click resets the width; with the keyboard, Left and
/// Right widen and narrow it by 16 px and Home resets it. The handle only reports; the panel decides the width.
/// </summary>
internal sealed class ResizeGrip : Grid
{
    private const double KeyStep = 16;
    private double _startX;
    private bool _dragging;

    public ResizeGrip()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        AutomationProperties.SetAutomationId(this, "details.resize");
        AutomationProperties.SetName(this, "Resize the session panel: Left widens it, Right narrows it, Home resets it");
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => _dragging = false;
        DoubleTapped += (_, args) =>
        {
            args.Handled = true;
            Reset?.Invoke();
        };
        KeyDown += OnKey;
    }

    /// <summary>A drag started: the panel should keep its width as it is now.</summary>
    public Action? Started { get; set; }

    /// <summary>The pointer moved this many pixels to the left of where the drag started (negative: to the right).</summary>
    public Action<double>? Dragged { get; set; }

    /// <summary>The drag ended.</summary>
    public Action? Ended { get; set; }

    /// <summary>The width should go back to its default.</summary>
    public Action? Reset { get; set; }

    /// <summary>The width should change by this many pixels, from the keyboard.</summary>
    public Action<double>? Stepped { get; set; }

    private void OnPressed(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = CapturePointer(args.Pointer);
        _startX = args.GetCurrentPoint(null).Position.X;
        args.Handled = true;
        Started?.Invoke();
    }

    private void OnMoved(object sender, PointerRoutedEventArgs args)
    {
        if (_dragging)
        {
            Dragged?.Invoke(_startX - args.GetCurrentPoint(null).Position.X);
            args.Handled = true;
        }
    }

    private void OnReleased(object sender, PointerRoutedEventArgs args)
    {
        if (_dragging)
        {
            _dragging = false;
            ReleasePointerCapture(args.Pointer);
            args.Handled = true;
            Ended?.Invoke();
        }
    }

    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        switch (args.Key)
        {
            case VirtualKey.Left:
                Stepped?.Invoke(KeyStep);
                break;
            case VirtualKey.Right:
                Stepped?.Invoke(-KeyStep);
                break;
            case VirtualKey.Home:
                Reset?.Invoke();
                break;
            default:
                return;
        }

        args.Handled = true;
    }
}
