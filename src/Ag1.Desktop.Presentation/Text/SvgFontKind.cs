namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The kind of font a drawing's text asks for, drawn in a font installed with Windows: whatever family the drawing names, it is
/// read only as one of these three, and nothing is ever loaded from the drawing or from anywhere it points.
/// </summary>
public enum SvgFontKind
{
    /// <summary>A sans-serif font, drawn in Segoe UI Variable.</summary>
    Sans,

    /// <summary>A serif font, drawn in Georgia, else Cambria.</summary>
    Serif,

    /// <summary>A font of fixed width, drawn in Cascadia Mono, else Consolas.</summary>
    Mono,
}
