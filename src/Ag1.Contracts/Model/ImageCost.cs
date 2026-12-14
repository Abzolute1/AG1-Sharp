using Ag1.Domain.Providers;

namespace Ag1.Contracts.Model;

/// <summary>
/// What an image costs in input tokens, estimated per wire (images of 2026-12-04, D-P8-75), so that the context meter and the
/// compaction rules count an image neither as free nor as its byte count. Each rule is the provider's published one, stated here:
/// <list type="bullet">
/// <item>Anthropic: width times height over 750.</item>
/// <item>OpenAI (Chat Completions and Responses, detail high): fitted into 2048 by 2048, then its short side to 768; 85 plus 170 per
/// 512-pixel tile.</item>
/// <item>Gemini: 258 for an image within 384 by 384; else 258 per 768-pixel tile.</item>
/// <item>A local llama.cpp server with a projector: one token per 28 by 28 pixels (Qwen's vision encoder, which merges 14-pixel
/// patches two by two), plus 2 for the image's start and end.</item>
/// </list>
/// A model's own count may differ; the calibration of a session corrects estimates as a whole, not per image.
/// </summary>
public static class ImageCost
{
    /// <summary>The wire's rule for <paramref name="profile"/>.</summary>
    public static ImageWire WireOf(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Protocol switch
        {
            ProviderProtocol.Anthropic => ImageWire.Anthropic,
            ProviderProtocol.Gemini => ImageWire.Gemini,
            ProviderProtocol.OpenAiCompat when profile.SelfHosted => ImageWire.Local,
            _ => ImageWire.OpenAi,
        };
    }

    /// <summary>The estimated input tokens of an image of <paramref name="width"/> by <paramref name="height"/> on <paramref name="wire"/>.</summary>
    public static int Tokens(ImageWire wire, int width, int height)
    {
        long w = Math.Max(1, width), h = Math.Max(1, height);
        return wire switch
        {
            ImageWire.Anthropic => (int)Math.Ceiling(w * h / 750.0),
            ImageWire.Gemini => w <= 384 && h <= 384 ? 258 : (int)(Tiles(w, 768) * Tiles(h, 768) * 258),
            ImageWire.Local => (int)(Tiles(w, 28) * Tiles(h, 28)) + 2,
            _ => OpenAi(w, h),
        };
    }

    /// <summary>The estimated input tokens of <paramref name="image"/> on <paramref name="wire"/>.</summary>
    public static int Tokens(ImageWire wire, ImagePart image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Tokens(wire, image.Width, image.Height);
    }

    private static int OpenAi(long width, long height)
    {
        double fit = Math.Min(1.0, 2048.0 / Math.Max(width, height));
        double w = width * fit, h = height * fit;
        double shortSide = Math.Min(w, h);
        double scale = shortSide > 768 ? 768 / shortSide : 1.0;
        long tiles = Tiles((long)Math.Ceiling(w * scale), 512) * Tiles((long)Math.Ceiling(h * scale), 512);
        return (int)(85 + (170 * tiles));
    }

    private static long Tiles(long side, int tile) => (side + tile - 1) / tile;
}
