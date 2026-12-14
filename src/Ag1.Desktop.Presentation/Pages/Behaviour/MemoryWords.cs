using System.Globalization;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The working-memory choices in words (context pass 2B, the owner's "Yes, build that" of 2026-12-03): Auto, Lean, Balanced and Roomy,
/// each with one line on the trade, drawn from the Host's own sentences (<c>ContextWords.Reason</c>); a fixed ceiling in tokens is the
/// Advanced choice. Never a percentage or a ratio.
/// </summary>
public static class MemoryWords
{
    /// <summary>The words of the modes on the wire.</summary>
    public const string Auto = "auto", Lean = "lean", Balanced = "balanced", Roomy = "roomy", Fixed = "fixed";

    /// <summary>The smallest fixed ceiling the Host takes (<c>context.mode.set</c>).</summary>
    public const int MinCeiling = 4_096;

    /// <summary>The largest fixed ceiling the Host takes.</summary>
    public const int MaxCeiling = 10_000_000;

    /// <summary>The segmented choice's modes, in order, with their labels.</summary>
    public static IReadOnlyList<(string Key, string Label)> Choices { get; } = [(Auto, "Auto"), (Lean, "Lean"), (Balanced, "Balanced"), (Roomy, "Roomy")];

    /// <summary>The one line on what <paramref name="mode"/> trades, or what a fixed <paramref name="ceiling"/> holds.</summary>
    public static string Trade(string mode, int? ceiling) => mode switch
    {
        Lean => "Fastest and cheapest. Keeps less in view, so the model reads back more.",
        Balanced => "Between Lean and Roomy in speed, cost and what stays in view.",
        Roomy => "Keeps more in view. Slower, and costs more.",
        Fixed when ceiling is { } tokens => "Fixed at " + Tokens(tokens) + ", as set under Advanced.",
        _ => "Starts at what was measured for this model, then adjusts as the session shows what it needs.",
    };

    /// <summary>A count of tokens as a person reads it: "64,000 tokens".</summary>
    public static string Tokens(int tokens) => tokens.ToString("N0", CultureInfo.InvariantCulture) + " tokens";

    /// <summary>
    /// A ceiling typed in the Advanced field: its tokens, null for an empty field, or a problem in plain words. Spaces, commas and points
    /// between thousands are allowed.
    /// </summary>
    public static (int? Ceiling, string? Problem) ReadCeiling(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string digits = new([.. text.Where(static c => c is not (' ' or ',' or '.' or ' ' or ' '))]);
        if (digits.Length == 0)
        {
            return (null, null);
        }

        string range = MinCeiling.ToString("N0", CultureInfo.InvariantCulture) + " to " + MaxCeiling.ToString("N0", CultureInfo.InvariantCulture);
        return !digits.All(char.IsAsciiDigit) || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            ? (null, "Type the ceiling as a whole number of tokens, " + range + ".")
            : value is < MinCeiling or > MaxCeiling
                ? (null, "A ceiling is " + range + " tokens.")
                : ((int)value, null);
    }
}
