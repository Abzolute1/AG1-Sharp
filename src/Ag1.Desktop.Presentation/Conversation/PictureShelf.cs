using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The pictures the Host kept for one answer (images out of 2026-12-05, rows D-P8-110 and D-P8-112), looked up by the address the answer
/// names each by, as <see cref="AnswerPictures.Key"/> keys it. While the answer arrives nothing is kept yet and each picture is its
/// caption's placeholder; once it is recorded, a picture the Host kept nothing for is said not to have been kept.
/// </summary>
public sealed class PictureShelf
{
    private readonly Dictionary<string, ConversationImageBody> _byKey;
    private readonly IReadOnlyList<ConversationImageBody> _images;

    /// <summary>The shelf of an answer the Host recorded: its pictures, read through <paramref name="reader"/>.</summary>
    internal PictureShelf(IReadOnlyList<ConversationImageBody>? images, ImageReader? reader)
        : this(images ?? [], reader, final: true)
    {
    }

    private PictureShelf(IReadOnlyList<ConversationImageBody> images, ImageReader? reader, bool final)
    {
        _images = images;
        Reader = reader;
        Final = final;
        _byKey = new Dictionary<string, ConversationImageBody>(StringComparer.Ordinal);
        foreach (ConversationImageBody image in images)
        {
            _byKey.TryAdd(image.Target, image);
            _byKey.TryAdd(Loose(image.Target), image);
        }
    }

    /// <summary>The shelf of an answer that still arrives: each picture waits, its caption in its place.</summary>
    public static PictureShelf Arriving { get; } = new([], null, final: false);

    /// <summary>Whether the answer is recorded, so what is not on the shelf was not kept.</summary>
    public bool Final { get; }

    /// <summary>How the pictures' pixels are read from the Host; null where none is reachable.</summary>
    public ImageReader? Reader { get; }

    /// <summary>The pictures the model returned itself, in order, which no address names: shown after the answer's text.</summary>
    public IReadOnlyList<AnswerPicture> ModelImages => Numbered(AnswerPictures.ModelImage);

    /// <summary>
    /// The pictures kept under <paramref name="prefix"/> and a number, in order, such as a model's own images or an MCP result's
    /// (<c>mcp-image:</c>), each called "Picture" and its number.
    /// </summary>
    public IReadOnlyList<AnswerPicture> Numbered(string prefix) =>
        [.. _images.Where(image => image.Target.StartsWith(prefix, StringComparison.Ordinal)).Select(image => Of(image, "Picture " + image.Target[prefix.Length..], image.Target))];

    /// <summary>The picture the answer names <paramref name="target"/>, captioned <paramref name="caption"/>.</summary>
    public AnswerPicture Find(string caption, string target)
    {
        ArgumentNullException.ThrowIfNull(caption);
        ArgumentNullException.ThrowIfNull(target);
        if (AnswerPictures.IsWeb(target))
        {
            return new AnswerPicture(caption, target, Problem: AnswerPictureWords.Web);
        }

        string key = AnswerPictures.Key(target);
        return _byKey.TryGetValue(key, out ConversationImageBody? kept) || _byKey.TryGetValue(Loose(key), out kept)
            ? Of(kept, caption, target)
            : new AnswerPicture(caption, target, Problem: Final ? AnswerPictureWords.NotKept : null);
    }

    /// <summary>Whether this shelf shows the same as <paramref name="other"/>.</summary>
    public bool Same(PictureShelf? other) =>
        other is not null && Final == other.Final && ReferenceEquals(Reader, other.Reader) && _images.SequenceEqual(other._images);

    private AnswerPicture Of(ConversationImageBody kept, string caption, string target)
    {
        if (kept.Digest is not { } digest || kept.Problem is not null)
        {
            return new AnswerPicture(caption, target, Problem: kept.Problem ?? AnswerPictureWords.Unreadable);
        }

        var picture = new AnswerPicture(caption, target);
        bool drawing = string.Equals(kept.MediaType, "image/svg+xml", StringComparison.Ordinal);
        return picture with { Image = new ShownImage(picture.Name, digest, Math.Max(1, kept.Width), Math.Max(1, kept.Height)) { Reader = Reader }, Drawing = drawing };
    }

    /// <summary>A key as it is compared when it is not found as written: <c>/</c> between parts, no leading <c>./</c>, any case.</summary>
    private static string Loose(string key)
    {
        string loose = key.Replace('\\', '/');
        while (loose.StartsWith("./", StringComparison.Ordinal))
        {
            loose = loose[2..];
        }

        return loose.ToUpperInvariant();
    }
}
