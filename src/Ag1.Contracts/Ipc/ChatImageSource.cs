using Ag1.Contracts.Model;
using Ag1.Domain.Providers;

namespace Ag1.Contracts.Ipc;

/// <summary>Derives one image capability from the owner's current message, never from the transcript text.</summary>
public static class ChatImageSource
{
    /// <summary>Only a single generated raster result is unambiguous. Inline links and file previews are never edit sources.</summary>
    public static ImagePart? From(IReadOnlyList<ConversationImageBody>? pictures) =>
        pictures is [{ Target: AnswerPictures.ModelImage + "1", Digest: { } digest, Width: > 0, Height: > 0, MediaType: "image/png" or "image/jpeg", Problem: null } one]
            ? new ImagePart(one.MediaType is "image/png" ? "previous.png" : "previous.jpg", one.MediaType, digest, one.Width, one.Height) : null;

    /// <summary>Never carry a source to a fresh request, an uncertain visual request or an ordinary text turn.</summary>
    public static ImageTool? ForMessage(ImageTool? allowed, string text, int attachments = 0) => allowed is null || attachments > 1 ? null :
        ImageIntent.Read(text, allowed.Source is not null || attachments == 1) switch
        {
            // The Host determines whether this file really is an image and supplies its digest.
            ImagePurpose.Edit or ImagePurpose.Create when attachments == 1 => allowed with { Source = null, Required = true },
            _ when attachments > 0 => null,
            ImagePurpose.Edit when allowed.Source is not null => allowed with { Required = true },
            ImagePurpose.Create => allowed with { Source = null, Required = true },
            ImagePurpose.AskModel => allowed with { Source = null, Required = false },
            _ => null,
        };
}
