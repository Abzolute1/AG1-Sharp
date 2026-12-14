using Ag1.Domain.Primitives;

namespace Ag1.Domain.Preview;

/// <summary>
/// A picture the preview took for a model that sees (plan revision 183, row D-P8-106): encoded by the Host within the limits of an image
/// sent to a model, stored once in the blob store under its digest, and named here, so that the journal, the tool's receipt and a replay
/// carry the reference and never the pixels.
/// </summary>
/// <param name="Name">What it shows, as a file name, such as <c>home.html.png</c>.</param>
/// <param name="MediaType"><c>image/png</c> or <c>image/jpeg</c>.</param>
/// <param name="Digest">The SHA-256 of the bytes, which is the blob that holds them.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
public sealed record PreviewPicture(string Name, string MediaType, Sha256Digest Digest, int Width, int Height);
