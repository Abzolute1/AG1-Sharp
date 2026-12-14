namespace Ag1.Desktop.Presentation.Text;

/// <summary>Where a line of a drawing's text stands against its position, as SVG's <c>text-anchor</c> says.</summary>
public enum SvgTextAnchor
{
    /// <summary>It starts at its position.</summary>
    Start,

    /// <summary>Its middle is at its position.</summary>
    Middle,

    /// <summary>It ends at its position.</summary>
    End,
}
