using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace Ag1.Desktop.Views;

/// <summary>Map input to the picture, excluding the letterbox. The brush is also operable with Tab, arrows and Space.</summary>
internal sealed class ImageBrushSurface
{
    private readonly Grid _surface;
    private readonly Image _tint;
    private readonly Ellipse[] _ring;
    private readonly Func<int> _radius;
    private readonly Func<bool> _erase;
    private readonly Action _changed;
    private WriteableBitmap? _overlay;
    private byte[] _color = [];
    private uint? _pointer;
    private int _x;
    private int _y;

    public ImageBrushSurface(Grid surface, Image tint, Ellipse[] ring, Func<int> radius, Func<bool> erase, Action changed)
    {
        _surface = surface;
        _tint = tint;
        _ring = ring;
        _radius = radius;
        _erase = erase;
        _changed = changed;
        surface.PointerPressed += Press;
        surface.PointerMoved += Move;
        surface.PointerReleased += Release;
        surface.PointerCanceled += Release;
        surface.PointerCaptureLost += Release;
        surface.PointerExited += (_, _) => ShowBrush(false);
        surface.LostFocus += (_, _) => ShowBrush(false);
        surface.GotFocus += (_, _) => ShowBrush(true);
        surface.KeyDown += Key;
    }

    public ImageSelection? Selection { get; private set; }

    public void Use(ImageSelection? selection)
    {
        _pointer = null;
        _surface.ReleasePointerCaptures();
        ShowBrush(false);
        Selection = selection;
        _overlay = null;
        _tint.Source = null;
        _color = [];
        if (selection is not null)
        {
            _x = selection.Width / 2;
            _y = selection.Height / 2;
            _overlay = new WriteableBitmap(selection.Width, selection.Height);
            _tint.Source = _overlay;
            _color = new byte[selection.Width * selection.Height * 4];
            Draw();
        }
    }

    /// <summary>Repaint only affected rows while dragging. Clearing or undoing repaints the whole selection.</summary>
    public void Draw(int top = 0, int bottom = int.MaxValue)
    {
        if (Selection is not { } area || _overlay is null)
        {
            return;
        }

        int offset = Math.Max(0, top) * area.Width;
        int length = ((Math.Min(bottom, area.Height - 1) + 1) * area.Width) - offset;
        ReadOnlySpan<byte> mask = area.Pixels.Span.Slice(offset, length);
        Span<uint> colored = MemoryMarshal.Cast<byte, uint>(_color.AsSpan(offset * 4, length * 4));
        for (int i = 0; i < colored.Length; i++)
        {
            // Premultiplied turquoise on a transparent background.
            colored[i] = mask[i] == 0 ? 0u : 0xA014978Du;
        }

        using Stream target = _overlay.PixelBuffer.AsStream();
        target.Position = offset * 4;
        target.Write(_color, offset * 4, length * 4);
        _overlay.Invalidate();
    }

    public void UpdateBrush() => ShowBrush(_ring[0].Visibility == Visibility.Visible);

    private void Press(object sender, PointerRoutedEventArgs args)
    {
        if (Selection is not { } area || _pointer.HasValue || !args.GetCurrentPoint(_surface).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!_surface.CapturePointer(args.Pointer))
        {
            return;
        }

        _pointer = args.Pointer.PointerId;
        _surface.Focus(FocusState.Pointer);
        Locate(args.GetCurrentPoint(_surface).Position, area);
        int radius = Radius(area);
        area.Begin(_x, _y, radius, _erase());
        Draw(_y - radius, _y + radius);
        _changed();
        args.Handled = true;
    }

    private void Move(object sender, PointerRoutedEventArgs args)
    {
        if (Selection is not { } area || (_pointer.HasValue && _pointer != args.Pointer.PointerId))
        {
            return;
        }

        int oldY = _y;
        Locate(args.GetCurrentPoint(_surface).Position, area);
        if (_pointer.HasValue)
        {
            area.Move(_x, _y);
            int radius = Radius(area);
            Draw(Math.Min(_y, oldY) - radius, Math.Max(_y, oldY) + radius);
            args.Handled = true;
        }
    }

    private void Release(object sender, PointerRoutedEventArgs args)
    {
        if (_pointer != args.Pointer.PointerId)
        {
            return;
        }

        _pointer = null;
        _surface.ReleasePointerCapture(args.Pointer);
        Selection?.End();
        Draw();
        _changed();
        args.Handled = true;
    }

    private void Key(object sender, KeyRoutedEventArgs args)
    {
        if (Selection is not { } area || _pointer.HasValue)
        {
            return;
        }

        int radius = Radius(area);
        switch (args.Key)
        {
            case VirtualKey.Left: _x = Math.Max(0, _x - radius); break;
            case VirtualKey.Right: _x = Math.Min(area.Width - 1, _x + radius); break;
            case VirtualKey.Up: _y = Math.Max(0, _y - radius); break;
            case VirtualKey.Down: _y = Math.Min(area.Height - 1, _y + radius); break;
            case VirtualKey.Space:
                area.Begin(_x, _y, radius, _erase());
                area.End();
                Draw(_y - radius, _y + radius);
                _changed();
                break;
            default: return;
        }

        ShowBrush(true);
        args.Handled = true;
    }

    private void Locate(Point position, ImageSelection area)
    {
        _x = Math.Clamp((int)(position.X * area.Width / Math.Max(1, _surface.ActualWidth)), 0, area.Width - 1);
        _y = Math.Clamp((int)(position.Y * area.Height / Math.Max(1, _surface.ActualHeight)), 0, area.Height - 1);
        ShowBrush(true);
    }

    private int Radius(ImageSelection area) =>
        Math.Clamp((int)Math.Round(_radius() * area.Width / Math.Max(1, _surface.ActualWidth)), 1, 192);

    private void ShowBrush(bool visible)
    {
        if (Selection is not { } area)
        {
            return;
        }

        double radius = Radius(area) * _surface.ActualWidth / area.Width;
        foreach (Ellipse ring in _ring)
        {
            ring.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            ring.Width = ring.Height = Math.Max(2, 2 * radius);
            Canvas.SetLeft(ring, ((_x + 0.5) * _surface.ActualWidth / area.Width) - radius);
            Canvas.SetTop(ring, ((_y + 0.5) * _surface.ActualHeight / area.Height) - radius);
        }
    }
}
