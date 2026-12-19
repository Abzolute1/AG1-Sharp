using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Reads a session's images from the Host (<c>image.read</c>, images of 2026-12-04): pixels the Host decoded, scaled to fit what is
/// drawn. A read the Host refuses, or one cut by the connection ending, is no image: the box keeps its size and says the image's name.
/// </summary>
public sealed class ImageReader
{
    private readonly Func<ImageReadBody, CancellationToken, Task<ImageReadResultBody>> _call;
    private readonly SessionId _session;

    /// <summary>An editor in the same window may accept this picture while its chat is active.</summary>
    public Action<ShownImage>? Edit { get; set; }

    /// <summary>Reads through <paramref name="connection"/> for <paramref name="session"/>.</summary>
    internal ImageReader(HostConnection connection, SessionId session)
        : this((body, token) => connection.CallAsync<ImageReadBody, ImageReadResultBody>(ImageMethods.Read, body, token), session)
    {
    }

    /// <summary>Reads by <paramref name="call"/>, for a test.</summary>
    internal ImageReader(Func<ImageReadBody, CancellationToken, Task<ImageReadResultBody>> call, SessionId session)
    {
        _call = call;
        _session = session;
    }

    /// <summary>The image <paramref name="digest"/> at most <paramref name="maxSide"/> on a side, with its file when asked; null when it cannot be read.</summary>
    public async Task<ImageReadResultBody?> ReadAsync(Sha256Digest digest, int maxSide, bool withFile, CancellationToken cancellationToken)
    {
        try
        {
            return await _call(new ImageReadBody(_session, digest, maxSide, withFile ? true : null), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception missed) when (missed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            return null;
        }
    }
}
