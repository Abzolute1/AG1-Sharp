namespace Ag1.Host.Preview.Mockups;

/// <summary>What a mockup's HTML is, which decides how it is served (2026-12-10).</summary>
internal enum MockupKind
{
    /// <summary>A fragment, wrapped in a styled document.</summary>
    Fragment,

    /// <summary>A complete HTML document, served as given with the script added.</summary>
    Document,

    /// <summary>An SVG document, served as SVG with the script added.</summary>
    Svg,
}
