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
            : Check(await conversations.ReadAsync(new ConversationReadBody(session, ChatPictureTurn.Limit), cancellationToken).ConfigureAwait(false), requested);
        return requested with { Source = selected.Filled(await BytesAsync(selected, cancellationToken).ConfigureAwait(false)) };
    }

    public async Task<ImageRenderBody> ResumeAsync(SessionId session, ImageRenderBody request, CancellationToken cancellationToken)
    {
        if (request.Previous is not { } expected || request.Source is not null || request.Mask is not null
            || Domain.Providers.ImageIntent.Read(request.Prompt, hasSource: true) != Domain.Providers.ImagePurpose.Edit)
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "Choose one picture to edit.");
        }

        ConversationBody page = await conversations.ReadAsync(new ConversationReadBody(session, ChatPictureTurn.Limit), cancellationToken).ConfigureAwait(false);
        if (Latest(page) is not { } selected || selected.Digest != expected)
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "The picture changed. Choose Edit on the picture you want to use.");
        }

        return request with { Previous = null, Source = await BytesAsync(selected, cancellationToken).ConfigureAwait(false) };
    }

    private async Task<ReadOnlyMemory<byte>> BytesAsync(ImagePart selected, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> bytes = await ImageFeed.ReadAsync(blobs, selected, ImageStudio.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        return bytes.IsEmpty
            ? throw new Ag1Exception(ErrorCodes.EntityNotFound, "The previous image is no longer available. Add it to your message to edit it.")
            : bytes;
    }

    private static ImagePart? Latest(ConversationBody page) =>
        ChatPictureTurn.Recent(page.Turns.TakeLast(ChatPictureTurn.Limit).Reverse().Select(static turn =>
            new ChatPictureTurn(turn is { Outcome: TurnOutcome.EndTurn, GoalTurn: null, UnderGoal: not true, PromptTruncated: false, Answers.Count: > 0 },
                turn.Prompt, turn.UploadedImage, turn.Answers is [.., var answer] ? answer.Images : null)));

    internal static ImagePart Check(ConversationBody page, ImageTool requested)
    {
        if (requested is { Required: true, Source: { } selected } && Latest(page) == selected)
        {
            return selected;
        }

        throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "The last image has changed. Choose Edit on the picture you want to use.");
    }
}
