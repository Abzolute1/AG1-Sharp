using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Images;

/// <summary>A kept picture as <c>conversation.read</c> gives it to a client (images out of 2026-12-05).</summary>
internal static class PictureBodies
{
    /// <summary><paramref name="image"/> as a client reads it.</summary>
    public static ConversationImageBody Of(AnswerImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return image.Digest is { } text && Sha256Digest.TryParse(text, out Sha256Digest digest)
            ? new ConversationImageBody(image.Target, digest, image.Width, image.Height, image.MediaType)
            : new ConversationImageBody(image.Target, Problem: image.Problem ?? AnswerPictureWords.Unreadable);
    }

    /// <summary>The pictures among a response's <paramref name="events"/>; null when it shows none.</summary>
    public static IReadOnlyList<ConversationImageBody>? Of(IReadOnlyList<ModelEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        List<ConversationImageBody> pictures = [.. events.OfType<AnswerImage>().Select(Of)];
        return pictures.Count == 0 ? null : pictures;
    }
}
