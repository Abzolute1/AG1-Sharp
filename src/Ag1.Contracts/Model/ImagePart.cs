using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Model;

/// <summary>
/// An image the user attached to a message (images of 2026-12-04, D-P8-75): stored once in the blob store under its digest and named
/// here, so that a message, a journal record and a replay carry the reference and never the pixels. The Host fills the bytes
/// (<see cref="Filled"/>) from the blob store just before a request leaves, and each provider adapter writes them in its own wire's
/// form. The bytes are held in a field and read by methods, so no serializer sees them: only the five named members are its JSON.
/// </summary>
/// <param name="Name">The file's name as the user attached it, such as <c>screenshot.png</c>; said in place of the image to a model that cannot see.</param>
/// <param name="MediaType"><c>image/png</c> or <c>image/jpeg</c>: what the model is sent. Other kinds are converted by the Host before.</param>
/// <param name="Digest">The SHA-256 of the bytes sent, which is the blob that holds them.</param>
/// <param name="Width">Its width in pixels, at most <see cref="ImageLimits.MaxSide"/>.</param>
/// <param name="Height">Its height in pixels, at most <see cref="ImageLimits.MaxSide"/>.</param>
public sealed record ImagePart(string Name, string MediaType, Sha256Digest Digest, int Width, int Height)
{
    private ReadOnlyMemory<byte> _bytes;

    /// <summary>The same image holding <paramref name="bytes"/>, for the request that leaves now; never stored, never part of a digest.</summary>
    public ImagePart Filled(ReadOnlyMemory<byte> bytes)
    {
        ImagePart filled = this with { };
        filled._bytes = bytes;
        return filled;
    }

    /// <summary>The bytes the Host filled; empty when none were, and then a wire says the stated placeholder instead.</summary>
    public ReadOnlyMemory<byte> Bytes() => _bytes;

    /// <summary>The bytes as base64, as every wire carries them.</summary>
    public string Base64() => Convert.ToBase64String(_bytes.Span);

    /// <summary>The bytes as the data address of the OpenAI wires: <c>data:image/png;base64,…</c>.</summary>
    public string DataAddress() => "data:" + MediaType + ";base64," + Base64();
}
