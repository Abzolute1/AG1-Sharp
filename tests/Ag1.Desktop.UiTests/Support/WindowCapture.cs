using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.Storage.Xps;
using Windows.Win32.UI.HiDpi;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The pixels of one top-level window, as the window itself draws them (<c>PrintWindow</c> with full content, so
/// another window over it does not matter), in physical pixels, cut to the frame Windows shows: the invisible resize
/// borders around it are left out.
/// </summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">Top-down rows of <c>0x00RRGGBB</c>.</param>
internal sealed record WindowCapture(int Width, int Height, uint[] Pixels)
{
    /// <summary>Captures the window <paramref name="handle"/>.</summary>
    /// <exception cref="InvalidOperationException">Windows could not capture it.</exception>
    public static unsafe WindowCapture Of(HWND handle)
    {
        DPI_AWARENESS_CONTEXT previous = UiNative.SetThreadDpiAwarenessContext(new DPI_AWARENESS_CONTEXT((void*)-4));
        try
        {
            if (!UiNative.GetWindowRect(handle, out RECT bounds))
            {
                throw new InvalidOperationException("The window's bounds could not be read.");
            }

            RECT shown = bounds;
            _ = UiNative.DwmGetWindowAttribute(handle, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &shown, (uint)sizeof(RECT));
            int width = bounds.right - bounds.left;
            int height = bounds.bottom - bounds.top;
            HDC screen = UiNative.GetDC(HWND.Null);
            HDC memory = UiNative.CreateCompatibleDC(screen);
            try
            {
                var info = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)sizeof(BITMAPINFOHEADER),
                        biWidth = width,
                        biHeight = -height,
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0,
                    },
                };
                void* bits;
                HBITMAP bitmap = UiNative.CreateDIBSection(memory, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
                if (bitmap.IsNull)
                {
                    throw new InvalidOperationException("No bitmap could be made for the capture.");
                }

                try
                {
                    HGDIOBJ old = UiNative.SelectObject(memory, (HGDIOBJ)bitmap.Value);
                    bool printed = UiNative.PrintWindow(handle, memory, (PRINT_WINDOW_FLAGS)2);
                    UiNative.SelectObject(memory, old);
                    if (!printed)
                    {
                        throw new InvalidOperationException("The window did not print itself.");
                    }

                    int left = Math.Clamp(shown.left - bounds.left, 0, width - 1);
                    int top = Math.Clamp(shown.top - bounds.top, 0, height - 1);
                    int keptWidth = Math.Clamp(shown.right - shown.left, 1, width - left);
                    int keptHeight = Math.Clamp(shown.bottom - shown.top, 1, height - top);
                    var all = new ReadOnlySpan<uint>(bits, width * height);
                    uint[] pixels = new uint[keptWidth * keptHeight];
                    for (int y = 0; y < keptHeight; y++)
                    {
                        all.Slice(((top + y) * width) + left, keptWidth).CopyTo(pixels.AsSpan(y * keptWidth));
                    }

                    for (int index = 0; index < pixels.Length; index++)
                    {
                        pixels[index] &= 0x00ffffffu;
                    }

                    return new WindowCapture(keptWidth, keptHeight, pixels);
                }
                finally
                {
                    UiNative.DeleteObject((HGDIOBJ)bitmap.Value);
                }
            }
            finally
            {
                UiNative.DeleteDC(memory);
                _ = UiNative.ReleaseDC(HWND.Null, screen);
            }
        }
        finally
        {
            UiNative.SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>
    /// Captures the window once it has stopped changing: the same pixels for <paramref name="still"/>, so that a
    /// transition still running is not what is kept. It captures again and again rather than sleeping.
    /// </summary>
    /// <exception cref="TimeoutException">The window kept changing for 10 s.</exception>
    public static WindowCapture Settled(HWND handle, TimeSpan still, Action<WindowCapture, WindowCapture>? onMovement = null)
    {
        long began = TimeProvider.System.GetTimestamp();
        WindowCapture last = Of(handle);
        WindowCapture previous = last;
        long since = TimeProvider.System.GetTimestamp();
        int changes = 0, left = 0, top = 0, right = 0, bottom = 0;
        while (TimeProvider.System.GetElapsedTime(began) < TimeSpan.FromSeconds(10))
        {
            WindowCapture next = Of(handle);
            if (next.Width != last.Width || next.Height != last.Height || !next.Pixels.AsSpan().SequenceEqual(last.Pixels))
            {
                changes++;
                if (last.Width == next.Width && last.Height == next.Height && TimeProvider.System.GetElapsedTime(began) > TimeSpan.FromSeconds(9))
                {
                    left = next.Width;
                    top = next.Height;
                    right = bottom = 0;
                    for (int index = 0; index < next.Pixels.Length; index++)
                    {
                        if (next.Pixels[index] != last.Pixels[index])
                        {
                            left = Math.Min(left, index % next.Width);
                            right = Math.Max(right, index % next.Width);
                            top = Math.Min(top, index / next.Width);
                            bottom = Math.Max(bottom, index / next.Width);
                        }
                    }
                }

                previous = last;
                last = next;
                since = TimeProvider.System.GetTimestamp();
            }
            else if (TimeProvider.System.GetElapsedTime(since) >= still)
            {
                return last;
            }
        }

        onMovement?.Invoke(previous, last);
        throw new TimeoutException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"The window kept changing for 10 s. {changes} changes in {last.Width} × {last.Height}, last at ({left}, {top}) to ({right}, {bottom})."));
    }

    /// <summary>The share of the pixels that are exactly <paramref name="rgb"/>, a <c>#rrggbb</c> value.</summary>
    public double ShareOf(string rgb)
    {
        uint colour = Convert.ToUInt32(rgb[1..], 16);
        return (double)Pixels.Count(pixel => pixel == colour) / Pixels.Length;
    }

    /// <summary>How many distinct colours the capture holds; a window that drew nothing holds one.</summary>
    public int Colours => Pixels.Distinct().Count();

    /// <summary>Writes the capture as a PNG file.</summary>
    public void Save(string path) => Png.Write(path, Width, Height, Pixels);
}
