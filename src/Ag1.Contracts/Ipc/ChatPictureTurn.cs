using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Ipc;

/// <summary>Only the current chat can supply a recent edit source. No prompt grants access to a picture.</summary>
public sealed record ChatPictureTurn(bool Eligible, string Prompt, Sha256Digest? Upload, IReadOnlyList<ConversationImageBody>? Results)
{
    /// <summary>Permit a short discussion about the picture between creating it and asking for a correction.</summary>
    public const int Limit = 4;

    /// <summary>Resolve the nearest unambiguous result or owner photo. Stop at an unrelated turn or a missing source.</summary>
    public static ImagePart? Recent(IEnumerable<ChatPictureTurn> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        foreach (ChatPictureTurn turn in newestFirst.Take(Limit))
        {
            if (!turn.Eligible)
            {
                return null;
            }

            if (turn.Results is { Count: > 0 })
            {
                return ChatImageSource.From(turn.Results);
            }

            if (turn.Upload is { } verified)
            {
                // A pasted marker is text. Require the separate digest recorded by the Host, never a bare name or path.
                return AttachedImageBlocks.Split(turn.Prompt).Images is [{ Image: { } original }] && original.Digest == verified
                    ? original with { Name = original.MediaType is "image/png" ? "previous.png" : "previous.jpg" } : null;
            }

            if (!Domain.Providers.ImageIntent.DiscussesPicture(turn.Prompt))
            {
                return null;
            }
        }

        return null;
    }
}
