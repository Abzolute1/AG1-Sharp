using System.Globalization;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The short ids of to-do items (2026-12-10): <c>t1</c>, <c>t2</c>, ... by <see cref="TodoItem.Number"/>, what the model is shown in
/// place of the journal's <c>tdo_...</c>. Those are version-7 identifiers, so the items of one batch share their first 13 hex digits
/// and differ in the middle, and models copied them wrongly (11 of 92 to-do requests of one engine in a week named an id that did not
/// exist, one of them a blend of two real ids). The journal keeps <see cref="Ag1.Domain.Ids.TodoItemId"/> as before.
/// </summary>
internal static class TodoNumbers
{
    /// <summary>The longest id the model gave that a refusal repeats.</summary>
    private const int ShownGiven = 64;

    /// <summary>The short id of <paramref name="item"/>: <c>t</c> and its number.</summary>
    public static string Short(TodoItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return "t" + item.Number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The number a short id names, in any of the spellings taken: <c>t7</c> (or <c>T7</c>), <c>#7</c> and <c>7</c>; null when
    /// <paramref name="given"/> is none of them.
    /// </summary>
    public static int? Number(string? given)
    {
        string text = (given ?? string.Empty).Trim();
        if (text.Length > 1 && text[0] is 't' or 'T' or '#')
        {
            text = text[1..];
        }

        return text.Length is > 0 and <= 9 && text.All(char.IsAsciiDigit) && int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture) is > 0 and var number
            ? number
            : null;
    }

    /// <summary><paramref name="given"/> as a refusal repeats it: cut, on one line.</summary>
    public static string Printable(string given) =>
        string.Concat((given.Length > ShownGiven ? given[..ShownGiven] : given).Select(static c => char.IsControl(c) ? ' ' : c));
}
