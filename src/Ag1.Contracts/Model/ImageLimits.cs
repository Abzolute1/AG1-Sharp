namespace Ag1.Contracts.Model;

/// <summary>
/// The limits of images a user attaches (images of 2026-12-04, D-P8-75), the same for every wire so that a conversation can move from
/// one model to another: an image larger than <see cref="MaxSide"/> or <see cref="MaxPixels"/> is scaled down before it is sent, and the
/// original is kept as the session's artifact. Each refusal is said in one sentence by <see cref="ImageWords"/>.
/// </summary>
public static class ImageLimits
{
    /// <summary>The most images one message takes.</summary>
    public const int MaxPerMessage = 8;

    /// <summary>The largest file taken as an image: 20 MB.</summary>
    public const long MaxSourceBytes = 20L * 1024 * 1024;

    /// <summary>The most pixels an image to be read may state (a guard against a file that claims a huge size): 50 million.</summary>
    public const long MaxSourcePixels = 50_000_000;

    /// <summary>
    /// The longest side of an image as it is sent: the longest Anthropic takes without scaling it itself, well inside what OpenAI, Gemini
    /// and a local projector take.
    /// </summary>
    public const int MaxSide = 1568;

    /// <summary>The most pixels of an image as it is sent: about 1.15 megapixels, the size Anthropic recommends.</summary>
    public const int MaxPixels = 1_150_000;

    /// <summary>The most bytes of an image as it is sent; a larger PNG goes as a JPEG. Its base64 stays under 5 MB, Anthropic's limit.</summary>
    public const int MaxSentBytes = 3_700_000;

    /// <summary>The size an image of <paramref name="width"/> by <paramref name="height"/> is sent at: unchanged when within the limits.</summary>
    public static (int Width, int Height) Fitted(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        double scale = Math.Min(1.0, Math.Min((double)MaxSide / Math.Max(width, height), Math.Sqrt((double)MaxPixels / ((double)width * height))));
        return scale >= 1.0 ? (width, height) : (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }
}
