namespace Ag1.Desktop.Presentation.Pages;

/// <summary>A server's logo as the Host decoded it (D-P8-56): <see cref="Size"/> square of premultiplied BGRA.</summary>
/// <param name="Pixels">Its pixels, four bytes each, row by row.</param>
/// <param name="Size">Its width and height in pixels.</param>
public sealed record CatalogLogo(ReadOnlyMemory<byte> Pixels, int Size)
{
    /// <summary>
    /// Whether it fills its square to the corners, as an avatar does, so that it fills its tile; one with a clear ground (a mark on
    /// transparency) is shown smaller on a light backing instead, where a dark mark stays visible.
    /// </summary>
    public bool FillsSquare
    {
        get
        {
            ReadOnlySpan<byte> pixels = Pixels.Span;
            if (Size < 1 || pixels.Length != Size * Size * 4)
            {
                return false;
            }

            int last = Size - 1;
            int[] corners = [0, last, last * Size, (last * Size) + last];
            foreach (int corner in corners)
            {
                if (pixels[(corner * 4) + 3] < 250)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
