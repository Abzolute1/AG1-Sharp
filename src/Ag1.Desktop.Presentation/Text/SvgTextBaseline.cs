namespace Ag1.Desktop.Presentation.Text;

/// <summary>Which line of a drawing's text sits on its y position, as SVG's <c>dominant-baseline</c> and <c>alignment-baseline</c> say.</summary>
public enum SvgTextBaseline
{
    /// <summary>The line letters stand on, SVG's default.</summary>
    Alphabetic,

    /// <summary>Half the height of a small letter above the alphabetic line.</summary>
    Middle,

    /// <summary>The middle of the font's height.</summary>
    Central,

    /// <summary>The line letters of hanging scripts hang from, near the top.</summary>
    Hanging,

    /// <summary>The top of the font's height.</summary>
    TextTop,

    /// <summary>The bottom of the font's height.</summary>
    TextBottom,
}
