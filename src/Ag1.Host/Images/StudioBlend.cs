namespace Ag1.Host.Images;

/// <summary>Blend only into a painted region. Protected pixels stay byte-for-byte identical to the working image.</summary>
internal static class StudioBlend
{
    public static void Apply(StudioPixels source, StudioPixels result, byte[] selection, CancellationToken cancellationToken)
    {
        int width = source.Width;
        int height = source.Height;
        int radius = Math.Clamp(Math.Min(width, height) / 40, 4, 32);
        byte[] depth = Depth(selection, width, radius);
        // Size the transition independently for each connected stroke. A tiny touch-up
        // must still take full effect next to a broad fill. The input mask stays binary.
        int[] region = new int[selection.Length];
        for (int at = 0; at < selection.Length; at++)
        {
            if (selection[at] == 0)
            {
                source.Data.AsSpan(at * 4, 4).CopyTo(result.Data.AsSpan(at * 4, 4));
            }
            else if (depth[at] > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                BlendRegion(source.Data, result.Data, width, at, depth, region);
            }
        }
    }

    // Taxicab distance to the nearest protected pixel, capped at the transition width.
    // At the canvas edge there is no neighbour to blend into.
    private static byte[] Depth(byte[] mask, int width, int radius)
    {
        byte[] depth = new byte[mask.Length];
        for (int p = 0; p < depth.Length; p++)
        {
            if (mask[p] != 0)
            {
                int left = p % width == 0 ? radius : 1 + depth[p - 1];
                int above = p < width ? radius : 1 + depth[p - width];
                depth[p] = (byte)Math.Min(radius, Math.Min(left, above));
            }
        }

        for (int p = depth.Length - 1; p >= 0; p--)
        {
            if (depth[p] > 0)
            {
                int right = (p + 1) % width == 0 ? radius : 1 + depth[p + 1];
                int below = p + width >= depth.Length ? radius : 1 + depth[p + width];
                depth[p] = (byte)Math.Min(depth[p], Math.Min(right, below));
            }
        }

        return depth;
    }

    private static void BlendRegion(byte[] before, byte[] after, int width, int start, byte[] depth, int[] region)
    {
        // Mark seen pixels in the high bit, then clear them once composited.
        int count = 0;
        int deepest = 0;
        void Add(int p)
        {
            if (depth[p] is > 0 and < 128)
            {
                deepest = Math.Max(deepest, depth[p]);
                depth[p] |= 128;
                region[count++] = p;
            }
        }

        Add(start);
        for (int i = 0; i < count; i++)
        {
            int p = region[i];
            if (p % width != 0)
            {
                Add(p - 1);
            }

            if ((p + 1) % width != 0)
            {
                Add(p + 1);
            }

            if (p >= width)
            {
                Add(p - width);
            }

            if (p + width < depth.Length)
            {
                Add(p + width);
            }
        }

        for (int i = 0; i < count; i++)
        {
            int p = region[i];
            int distance = depth[p] & 127;
            depth[p] = 0;
            if (deepest >= 4 && distance < deepest)
            {
                double t = (double)distance / deepest;
                Mix(before, after, p * 4, t * t * (3 - (2 * t)));
            }
        }
    }

    // The canvas stores straight BGRA. Weight by opacity so hidden RGB cannot tint a visible edge.
    private static void Mix(byte[] before, byte[] after, int offset, double weight)
    {
        double oldAlpha = before[offset + 3] * (1 - weight);
        double newAlpha = after[offset + 3] * weight;
        double total = oldAlpha + newAlpha;
        for (int channel = offset; channel < offset + 3; channel++)
        {
            after[channel] = total == 0 ? (byte)0 : (byte)Math.Round(((before[channel] * oldAlpha) + (after[channel] * newAlpha)) / total);
        }

        after[offset + 3] = (byte)Math.Round(total);
    }
}
