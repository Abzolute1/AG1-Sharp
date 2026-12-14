namespace Ag1.Desktop.Presentation.Text;

/// <summary>What a fill or a stroke of a drawing's text is.</summary>
internal enum SvgPaintKind
{
    /// <summary>A colour.</summary>
    Color,

    /// <summary>Nothing: <c>none</c>.</summary>
    None,

    /// <summary>The <c>color</c> property: <c>currentColor</c>.</summary>
    Current,

    /// <summary>A reference to something not drawn as a colour, such as a pattern, or to nothing.</summary>
    Unknown,
}
