namespace Ag1.Desktop.Presentation.Text;

/// <summary>How a table's column is aligned, as its delimiter row says (<c>:--</c>, <c>:-:</c>, <c>--:</c>).</summary>
public enum MarkdownAlignment
{
    /// <summary>No alignment was asked for: the start of the line.</summary>
    None,

    /// <summary>The start of the line.</summary>
    Left,

    /// <summary>The centre.</summary>
    Center,

    /// <summary>The end of the line, as figures are.</summary>
    Right,
}
