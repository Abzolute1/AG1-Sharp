using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// The owner's own budget numbers (row D-P8-87): read from what was typed, digit groups and spaces allowed, hours with a fraction; an
/// empty field is no limit (row D-P8-115). Checked only for sense, in one sentence that says which number and what it may be: there is no
/// highest limit.
/// </summary>
public static class GoalNumbers
{
    /// <summary>What a field without a limit says, as its placeholder.</summary>
    public const string NoLimitWords = "No limit";

    /// <summary>A whole number as typed, <c>2,000,000</c> or <c>2 000 000</c>; null when it is none.</summary>
    public static long? Whole(string? typed)
    {
        string digits = Clean(typed);
        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;
    }

    /// <summary>Hours as typed, <c>12</c> or <c>2.5</c>, in milliseconds; null when it is no number.</summary>
    public static long? Hours(string? typed)
    {
        string text = Clean(typed, groups: false).Replace(',', '.');
        return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double hours) && hours is >= 0 and < 100_000
            ? (long)Math.Round(hours * 3_600_000d)
            : null;
    }

    /// <summary>Whether a field was left empty, which is no limit.</summary>
    public static bool Empty(string? typed) => Clean(typed).Length == 0;

    /// <summary>
    /// What a field holds once it loses the keyboard (row D-P8-115): <paramref name="read"/>'s number, or no limit when it is empty;
    /// <paramref name="kept"/> when it holds no number, so that a slip goes back to what was there.
    /// </summary>
    public static T? Field<T>(string? typed, Func<string?, T?> read, T? kept)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(read);
        return Empty(typed) ? null : read(typed) ?? kept;
    }

    /// <summary>A whole number that fits a count of tool calls or requests; null when it is none.</summary>
    public static int? Count(string? typed) => Whole(typed) is long value ? (int)Math.Min(value, int.MaxValue - 1) : null;

    /// <summary>Hours of a time budget as a field shows them: <c>16</c>, <c>2.5</c>; empty for no limit.</summary>
    public static string HoursText(long? milliseconds) => milliseconds is { } ms ? (ms / 3_600_000d).ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>A whole number as a field shows it: <c>2,000,000</c>; empty for no limit.</summary>
    public static string WholeText(long? value) => value is { } number ? number.ToString("N0", CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>Why <paramref name="budgets"/> cannot start a goal, in one sentence; null when every number makes sense or is left out.</summary>
    public static string? Problem(GoalBudgetBody budgets)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        return budgets.Tokens is < 1 ? "Tokens are at least 1, or leave the field empty for no limit."
            : budgets.WallClockMs is < 60_000 ? "Hours of work are at least one minute, or leave the field empty for no limit."
            : budgets.ToolCalls is < 1 ? "Tool calls are at least 1, or leave the field empty for no limit."
            : budgets.ModelRequests is < 1 ? "Model requests are at least 1, or leave the field empty for no limit."
            : null;
    }

    /// <summary>What was typed without spaces; for a whole number, without its digit-group marks too.</summary>
    private static string Clean(string? typed, bool groups = true) =>
        new([.. (typed ?? string.Empty).Where(letter => !char.IsWhiteSpace(letter) && letter is not '_' && !(groups && letter is ',' or '.' or '\''))]);
}
