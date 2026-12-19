using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host.Events;

namespace Ag1.Host.Images;

/// <summary>The owner saw a specific result. A chat switch, concurrent send or stale reference cannot substitute another file.</summary>
internal sealed class ChatImageEdit(ConversationReader conversations, IBlobStore blobs)
{
    public async Task<ImageTool> CheckAsync(SessionId session, ImageTool requested, ImagePart? attached, CancellationToken cancellationToken)
    {
        ImagePart selected = attached is not null && attached == requested.Source
            ? attached
            : Check(await conversations.ReadAsync(new ConversationReadBody(session, 1), cancellationToken).ConfigureAwait(false), requested);
        ReadOnlyMemory<byte> bytes = await ImageFeed.ReadAsync(blobs, selected, ImageStudio.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        return bytes.IsEmpty
            ? throw new Ag1Exception(ErrorCodes.EntityNotFound, "The previous image is no longer available. Add it to your message to edit it.")
            : requested with { Source = selected.Filled(bytes) };
    }

    internal static ImagePart Check(ConversationBody page, ImageTool requested)
    {
        if (requested is { Required: true, Source: { } selected }
            && page.Turns is [.., { Outcome: TurnOutcome.EndTurn, GoalTurn: null, UnderGoal: not true, Answers: [.., { Images: { } pictures }] }]
            && ChatImageSource.From(pictures) == selected)
        {
            return selected;
        }

        throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "The last image has changed. Choose Edit on the picture you want to use.");
    }
}
