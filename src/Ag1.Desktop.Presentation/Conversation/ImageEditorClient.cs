using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>An editor belongs to one owner connection. Reconnecting never replays an image request.</summary>
public sealed class ImageEditorClient
{
    private static long _transfers;
    private readonly HostConnection _connection;

    internal ImageEditorClient(HostConnection connection) => _connection = connection;

    /// <summary>Decode one local file to a clean, upright working canvas, with no provider contact.</summary>
    public async Task<ImageCanvasBody> OpenAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length is 0 or > ImageStudio.MaxImportBytes)
        {
            throw new IOException("Choose a still image up to 20 MB.");
        }

        var request = new ImagePrepareBody(bytes);
        if (bytes.Length > ImageStudio.MaxFileBytes)
        {
            int half = bytes.Length / 2;
            long transfer = Interlocked.Increment(ref _transfers);
            var first = new ImagePrepareBody(bytes[..half]) { Transfer = transfer };
            await _connection.CallAsync<ImagePrepareBody, EmptyBody>(ImageMethods.Stage, first, cancellationToken).ConfigureAwait(false);
            request = new ImagePrepareBody(bytes[half..]) { Transfer = transfer };
        }

        return await _connection.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Show how to recover an owner connection without exposing the protocol message.</summary>
    public static string Explain(HostCallException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return string.Equals(failure.Code, Domain.Errors.ErrorCodes.RoleNotPermitted.Value, StringComparison.Ordinal)
            ? "Return to the AG1 window that opened this chat to create or edit a picture."
            : failure.Message;
    }

    /// <summary>One explicitly requested generation or edit.</summary>
    public Task<ImageCanvasBody> RenderAsync(ImageRenderBody request, CancellationToken cancellationToken) =>
        _connection.CallAsync<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, request, cancellationToken);
}
