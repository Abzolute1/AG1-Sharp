namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// One icon a server's record names (<c>server.json</c> of 2025-12-11, <c>icons</c>; D-P8-56), as <see cref="RegistryReader"/> kept it:
/// an https address of at most 255 characters on a public name, what kind of image its publisher says it is, its largest declared side
/// and the colour scheme it is drawn for. Nothing here was fetched; <see cref="CatalogIcons"/> fetches it only for a row that is shown.
/// </summary>
/// <param name="Source">Its address, https.</param>
/// <param name="MimeType">The kind of image its publisher declared, in lower case; null when not declared.</param>
/// <param name="Side">Its largest declared side in pixels; 0 for "any" or none declared.</param>
/// <param name="Theme"><c>light</c> or <c>dark</c>; null when drawn for either.</param>
internal sealed record CatalogIcon(Uri Source, string? MimeType, int Side, string? Theme)
{
    /// <summary>The endings of images the Host does not decode: SVG (see <see cref="CatalogIcons"/>), WebP and JPEG.</summary>
    private static readonly string[] Undecodable = [".svg", ".svgz", ".webp", ".jpg", ".jpeg"];

    /// <summary>Whether its declared kind is one the Host can decode: PNG or an icon file, or not declared (its bytes then decide).</summary>
    public bool Decodable => MimeType is null or "image/png" or "image/x-icon" or "image/vnd.microsoft.icon"
        && !Undecodable.Any(ending => Source.AbsolutePath.EndsWith(ending, StringComparison.OrdinalIgnoreCase));
}
