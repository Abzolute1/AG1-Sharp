using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>Owns the render callback and keeps the two text layers aligned as reasoning scrolls.</summary>
internal sealed class ThinkingSlide(Func<(int Lines, double Pitch, double Width)> metrics)
{
    /// <summary>Room beside the lines a band leaves for a glyph that reaches past the text's box, such as an italic's tail.</summary>
    private const double Overhang = 4;
    internal TranslateTransform Shift { get; } = new();
    internal TranslateTransform FadedShift { get; } = new();
    internal RectangleGeometry PlainClip { get; } = new();
    internal RectangleGeometry FadedClip { get; } = new();
    private double _slide;
    private double _slideFrom;
    private TimeSpan? _slideStart;
    private bool _sliding;

    /// <summary>The lines move up by <paramref name="moved"/>: they start that far below their place and ease into it.</summary>
    internal void Slide(int moved)
    {
        double pitch = metrics().Pitch;
        _slideFrom = Math.Min(_slide + (moved * pitch), ThinkingWindow.LongestSlide * pitch);
        _slide = _slideFrom;
        _slideStart = null;
        Paint();
        if (!_sliding)
        {
            CompositionTarget.Rendering += OnFrame;
            _sliding = true;
            Motion.Began();
        }
    }

    /// <summary>Ends a move at once: the lines stand in their place.</summary>
    internal void Settle()
    {
        if (_sliding)
        {
            CompositionTarget.Rendering -= OnFrame;
            _sliding = false;
        }

        (_slide, _slideStart) = (0, null);
        Paint();
    }

    private void OnFrame(object? sender, object args)
    {
        if (args is not RenderingEventArgs frame || !Motion.Enabled)
        {
            Settle();
            return;
        }

        _slideStart ??= frame.RenderingTime;
        double progress = (frame.RenderingTime - _slideStart.Value) / ThinkingWindow.Slide;
        if (progress >= 1)
        {
            Settle();
            return;
        }

        _slide = _slideFrom * (1 - ThinkingWindow.Ease(progress));
        Paint();
    }

    /// <summary>
    /// Puts both copies where the lines stand, <see cref="_slide"/> below their place while they move, and shows each through its band of
    /// the window: the faded copy through the faded line's, the plain copy through the rest. The bands stay on the window while the text
    /// moves under them.
    /// </summary>
    internal void Paint()
    {
        (Shift.Y, FadedShift.Y) = (_slide, _slide);
        (int lines, double pitch, double width) = metrics();
        width = Math.Max(0, width);
        double height = ThinkingWindow.Height(lines) * pitch;

        // A clip is in the copy's own coordinates, which stand above the window by the lines above it and move with the slide.
        double local = (ThinkingWindow.Above(lines) * pitch) - _slide;
        (double Top, double Bottom) plain = (0, height);
        if (ThinkingWindow.Band(lines, pitch) is { } band)
        {
            FadedClip.Rect = new Rect(-Overhang, band.Top + local, width + (2 * Overhang), band.Bottom - band.Top);
            plain = band.Top <= 0 ? (band.Bottom, height) : (0, band.Top);
        }

        PlainClip.Rect = new Rect(-Overhang, plain.Top + local, width + (2 * Overhang), Math.Max(0, plain.Bottom - plain.Top));
    }
}
