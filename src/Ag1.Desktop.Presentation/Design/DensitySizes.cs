namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The measures a <see cref="Density"/> sets (Settings → Appearance, 2026-12-03): the height of a list's row (the sidebar's sessions, the
/// Settings list's pages), of a menu's row, of a tall row of a Settings panel (a provider, a model), and the space above and below the
/// words of a Settings row. Comfortable is the design's own; each step is 4 px, on the spacing scale.
/// </summary>
/// <param name="RowHeight">A list's row.</param>
/// <param name="MenuRowHeight">A menu's row.</param>
/// <param name="TallRowHeight">A tall row of a Settings panel.</param>
/// <param name="RowPadding">The space above and below a Settings row's words.</param>
public sealed record DensitySizes(double RowHeight, double MenuRowHeight, double TallRowHeight, double RowPadding)
{
    /// <summary>The measures of <paramref name="density"/>.</summary>
    public static DensitySizes Of(Density density) => density switch
    {
        Density.Compact => new(26, 28, 52, 8),
        Density.Roomy => new(34, 36, 68, 16),
        _ => new(30, 32, 60, 12),
    };
}
