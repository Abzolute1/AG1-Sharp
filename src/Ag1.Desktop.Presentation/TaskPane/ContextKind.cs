using System.Globalization;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>One line of the context breakdown: a kind, its tokens and its share of the window, and the swatch it is drawn in.</summary>
/// <param name="Name">The kind in words: "Messages", "Kept for the answer".</param>
/// <param name="Tokens">Its tokens.</param>
/// <param name="Share">Its share of the window, from 0 to 1.</param>
/// <param name="Swatch">Which swatch: one of the constants below.</param>
public sealed record ContextKind(string Name, long Tokens, double Share, string Swatch)
{
    /// <summary>The conversation's swatch.</summary>
    public const string Messages = "messages";

    /// <summary>Tool results' swatch.</summary>
    public const string Results = "results";

    /// <summary>Tool definitions' swatch.</summary>
    public const string Tools = "tools";

    /// <summary>The smaller kinds' grey.</summary>
    public const string Rest = "rest";

    /// <summary>What is kept for the answer.</summary>
    public const string Reserved = "reserved";

    /// <summary>What is free: an outlined swatch.</summary>
    public const string Free = "free";

    /// <summary>Its tokens, short: <c>22.4K</c>.</summary>
    public string Shown => ContextPanel.Tokens(Tokens);

    /// <summary>Its share, to a tenth of a percent: <c>11.2%</c>.</summary>
    public string Percent => (Share * 100).ToString("0.0", CultureInfo.CurrentCulture) + "%";

    /// <summary>What a screen reader says of the line.</summary>
    public string AccessibleName => Name + ", " + Tokens.ToString("N0", CultureInfo.CurrentCulture) + " tokens, " + Percent;
}
