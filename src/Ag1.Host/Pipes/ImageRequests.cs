using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Images;

namespace Ag1.Host.Pipes;

/// <summary>Image previews and edits requested directly by the connected owner.</summary>
internal static class ImageRequests
{
    public static async Task<JsonElement> HandleAsync(string method, JsonElement? body, ImageReads images, StudioService? studio, CancellationToken cancellationToken) =>
        method switch
        {
            ImageMethods.Read => IpcBody.Encode(await images.ReadAsync(IpcBody.Decode<ImageReadBody>(body), cancellationToken).ConfigureAwait(false)),
            ImageMethods.Prepare => IpcBody.Encode(await StudioPixels.OpenAsync(IpcBody.Decode<ImagePrepareBody>(body), cancellationToken).ConfigureAwait(false)),
            ImageMethods.Render when studio is not null => IpcBody.Encode(await studio.RenderAsync(IpcBody.Decode<ImageRenderBody>(body), cancellationToken).ConfigureAwait(false)),
            _ => throw new Ag1Exception(ErrorCodes.MethodUnavailable, "Image generation is unavailable in this Host."),
        };
}
