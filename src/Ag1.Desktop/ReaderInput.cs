using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Ag1.Desktop;

/// <summary>
/// The reader's own hand on the transcript's scroller (the scroll fix of 2026-12-04): a wheel turn, a press on the scroller or its bar,
/// a touch or touchpad pan, or a key that scrolls. The follow rule and the reconnection's restore ask it whether the reader moved the
/// view since a given moment, so that what layout does to the offset is never taken for the reader's wish. Events already handled by
/// the scroller are seen too: it handles every one it scrolls by.
/// </summary>
internal sealed class ReaderInput
{
    private readonly ScrollViewer _scroll;

    public ReaderInput(ScrollViewer scroll)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        _scroll = scroll;
        scroll.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, args) => _ = Moved(args.GetCurrentPoint(scroll).Properties.MouseWheelDelta > 0)), handledEventsToo: true);
        scroll.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler((_, _) =>
            {
                Pressed = true;
                _ = Moved(up: null);
            }),
            handledEventsToo: true);
        scroll.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Pressed = false), handledEventsToo: true);
        scroll.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Pressed = false), handledEventsToo: true);
        scroll.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Pressed = false), handledEventsToo: true);
        scroll.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, args) => Key(args.Key)), handledEventsToo: true);
        scroll.DirectManipulationStarted += (_, _) => _ = Moved(up: null);
    }

    /// <summary>How many times the reader has put a hand on the view; a moment is this count, read then.</summary>
    public int Count { get; private set; }

    /// <summary>Whether a pointer is pressed on the view, as while its bar is dragged.</summary>
    public bool Pressed { get; private set; }

    /// <summary>Whether the latest input was a downward wheel step or key.</summary>
    public bool TowardEnd { get; private set; }

    /// <summary>A downward step can arrive while an earlier animation is already at the end.</summary>
    public event EventHandler? Down;

    /// <summary>Raised when the reader asked to go up: a wheel turned up or a key that scrolls up.</summary>
    public event EventHandler? Up;

    /// <summary>Whether the reader has put a hand on the view since <paramref name="moment"/>, a <see cref="Count"/> read then.</summary>
    public bool Since(int moment) => Count != moment;

#if DEBUG
    /// <summary>A wheel turn as the wheel's own handler counts it, for the debug build's scroll recorder (<see cref="ScrollProbe"/>), which moves no real wheel.</summary>
    internal void Wheel(bool up) => _ = Moved(up);
#endif

    private void Key(VirtualKey key)
    {
        switch (key)
        {
            case VirtualKey.Up or VirtualKey.PageUp or VirtualKey.Home:
                _ = Moved(up: true);
                break;
            case VirtualKey.Down or VirtualKey.PageDown or VirtualKey.End or VirtualKey.Space:
                _ = Moved(up: false);
                break;
            default:
                break;
        }
    }

    private bool Moved(bool? up)
    {
        Count++;
        TowardEnd = up == false;
        if (TowardEnd)
        {
            Down?.Invoke(this, EventArgs.Empty);
        }
        else if (up == true && _scroll.ScrollableHeight > 0)
        {
            Up?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }
}
