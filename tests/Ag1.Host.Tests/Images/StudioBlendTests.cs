using Ag1.Host.Images;

namespace Ag1.Host.Tests.Images;

public sealed class StudioBlendTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Protected_pixels_are_exact_the_transition_is_inside_and_a_small_separate_stroke_is_not_lost()
    {
        var source = Image(0, 255);
        var result = Image(255, 255);
        var mask = new byte[32 * 32];
        for (int y = 5; y <= 26; y++)
        {
            mask.AsSpan((y * 32) + 6, 20).Fill(255);
        }

        mask[0] = 255;
        mask[(15 * 32) + 15] = 0;
        byte[] copy = [.. mask];
        StudioBlend.Apply(source, result, mask, Ct);
        Assert.Equal(copy, mask);
        Assert.Equal(255, result.Data[0]);
        for (int p = 0; p < mask.Length; p++)
        {
            if (mask[p] == 0)
            {
                Assert.True(source.Data.AsSpan(p * 4, 4).SequenceEqual(result.Data.AsSpan(p * 4, 4)));
            }
        }

        Assert.InRange(At(result, 6), 1, 63);
        Assert.True(At(result, 6) < At(result, 7) && At(result, 7) < At(result, 8));
        Assert.Equal(255, At(result, 9));
        Assert.Equal(At(result, 6), At(result, 25));
        Assert.Equal(At(result, 6), At(result, 14));
    }

    [Fact]
    public void Transparency_cannot_bleed_the_hidden_color_and_painting_the_whole_image_has_no_artificial_edge()
    {
        var source = Image(255, 0);
        var result = Image(0, 255);
        var mask = new byte[32 * 32];
        mask.AsSpan(32 * 8, 32 * 16).Fill(255);
        StudioBlend.Apply(source, result, mask, Ct);
        int edge = (8 * 32) * 4;
        Assert.Equal(0, result.Data[edge]);
        Assert.InRange(result.Data[edge + 3], 1, 63);
        Assert.Equal(255, result.Data[(16 * 32 * 4) + 3]);
        result = Image(45, 217);
        byte[] copy = [.. result.Data];
        mask.AsSpan().Fill(255);
        StudioBlend.Apply(source, result, mask, Ct);
        Assert.Equal(copy, result.Data);
    }

    private static byte At(StudioPixels result, int column) => result.Data[((15 * 32) + column) * 4];

    private static StudioPixels Image(byte value, byte alpha)
    {
        byte[] data = new byte[32 * 32 * 4];
        for (int pos = 0; pos < data.Length; pos += 4)
        {
            data.AsSpan(pos, 3).Fill(value);
            data[pos + 3] = alpha;
        }

        return new StudioPixels(32, 32, data);
    }
}
