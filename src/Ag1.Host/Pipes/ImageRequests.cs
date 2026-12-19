using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Images;

namespace Ag1.Host.Pipes;

/// <summary>Image previews and edits requested directly by the connected owner.</summary>
internal static class ImageRequests
{
    public static async Task<JsonElement> HandleAsync(string method, JsonElement? body, ImageUpload upload, ImageReads images, StudioService? studio, SessionRequests sessions, CancellationToken cancellationToken) =>
        method switch
        {
            ImageMethods.Read => IpcBody.Encode(await images.ReadAsync(IpcBody.Decode<ImageReadBody>(body), cancellationToken).ConfigureAwait(false)),
            ImageMethods.Stage => IpcBody.Encode(upload.Stage(IpcBody.Decode<ImagePrepareBody>(body))),
            ImageMethods.Prepare => IpcBody.Encode(await StudioPixels.OpenAsync(upload.Complete(IpcBody.Decode<ImagePrepareBody>(body)), cancellationToken).ConfigureAwait(false)),
            ImageMethods.Render when studio is not null => IpcBody.Encode(await RenderAsync(IpcBody.Decode<ImageRenderBody>(body), studio, sessions, cancellationToken).ConfigureAwait(false)),
            _ => throw new Ag1Exception(ErrorCodes.MethodUnavailable, "Image generation is unavailable in this Host."),
        };

    private static async Task<ImageCanvasBody> RenderAsync(ImageRenderBody request, StudioService studio, SessionRequests sessions, CancellationToken cancellationToken)
    {
        if (request.Previous is not null && (request.SessionId is null || sessions.ImageEdits is null))
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "Reopen the chat containing the picture you want to edit.");
        }

        if (request.SessionId is not { } session)
        {
            return await studio.RenderAsync(request, cancellationToken).ConfigureAwait(false);
        }

        // Validate the prompt, consent and destination before resuming a chat or contacting a provider.
        _ = StudioWire.Origin(request);
        return await sessions.ImageAsync(session, async actor =>
        {
            if (request.Previous is not null)
            {
                request = await sessions.ImageEdits!.ResumeAsync(session, request, cancellationToken).ConfigureAwait(false);
            }

            ImageCanvasBody? canvas = null;
            try
            {
                var id = await actor.CreateImageAsync(request.Prompt, request.Source is not null, async stop =>
                {
                    canvas = await studio.RenderAsync(request, stop).ConfigureAwait(false);
                    return (canvas.Png, canvas.Width, canvas.Height);
                }, cancellationToken).ConfigureAwait(false);
                return canvas! with { SavedTurn = id };
            }
            catch (Exception error) when (canvas is not null && error is Ag1Exception or IOException or UnauthorizedAccessException)
            {
                // A completed, possibly billable, image is recoverable even if storage filled up.
                // No SavedTurn tells the desktop to keep the pixels available for Save as.
                return canvas;
            }
        }, cancellationToken).ConfigureAwait(false);
    }
}
