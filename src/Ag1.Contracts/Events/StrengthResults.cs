namespace Ag1.Contracts.Events;

/// <summary>
/// What a strength check measured (journal schema 15, 2026-12-10, the rigorous goal): of <see cref="Changes"/> small changes made one at
/// a time to the sources in a copy of the project, how many the tests caught by failing, and every change they did not notice. The changes
/// were drawn from <see cref="Sites"/> places a change could be made. A receipt passes only when the tests caught at least nine in ten of
/// at least twenty changes, or of every site when there are fewer than twenty (<see cref="Meets"/>).
/// </summary>
/// <param name="Caught">How many changes made the tests fail, or run past their time.</param>
/// <param name="Changes">How many changes were measured; 0 when none could be.</param>
/// <param name="Sites">How many places a change could be drawn from.</param>
/// <param name="Survivors">The changes the tests did not notice, ordered by path and line; as many as were not caught.</param>
public sealed record StrengthResults(int Caught, int Changes, int Sites, IReadOnlyList<StrengthSurvivor> Survivors)
{
    /// <summary>The most changes one check measures.</summary>
    public const int MaxChanges = 40;

    /// <summary>The fewest changes a passing check measures, unless there are fewer sites than this.</summary>
    public const int MinChanges = 20;

    /// <summary>The longest path of a survivor, in UTF-16 units.</summary>
    public const int MaxPath = 1_024;

    /// <summary>The longest line before or after a change, in UTF-16 units, as a survivor keeps it.</summary>
    public const int MaxLine = 512;

    /// <summary>Whether these results meet the bar: at least 0.90 caught of at least twenty changes, or of every site when there are fewer.</summary>
    public bool Meets() => Changes >= 1 && Changes >= Math.Min(MinChanges, Sites) && Caught * 10L >= Changes * 9L;

    /// <summary>
    /// Whether these results are well formed: counts that fit, one survivor for each change not caught, each with a path, a line, and a
    /// line before and after that differ, ordered by path and then line.
    /// </summary>
    public bool IsWellFormed() =>
        Caught >= 0
        && Changes is >= 0 and <= MaxChanges
        && Caught <= Changes
        && Sites >= Changes
        && Survivors.Count == Changes - Caught
        && Survivors.All(static survivor => survivor.IsWellFormed())
        && Survivors.Zip(Survivors.Skip(1)).All(static pair => StrengthSurvivor.Compare(pair.First, pair.Second) <= 0);

    /// <summary>Value equality, the survivors one by one.</summary>
    public bool Equals(StrengthResults? other) =>
        other is not null && Caught == other.Caught && Changes == other.Changes && Sites == other.Sites && Same.Items(Survivors, other.Survivors);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Caught, Changes, Sites, Survivors.Count);
}

/// <summary>A change of a strength check that the tests did not notice: where it was made, and the line before and after it.</summary>
/// <param name="Path">The source file, relative to the workspace root, with <c>/</c> between its parts.</param>
/// <param name="Line">The line changed, counted from 1.</param>
/// <param name="Before">The line as the workspace has it, cut around the change when it is long.</param>
/// <param name="After">The same line with the change, cut the same way.</param>
public sealed record StrengthSurvivor(string Path, int Line, string Before, string After)
{
    /// <summary>Whether it is well formed: a path, a line, and a line before and after that differ, each within its limit.</summary>
    public bool IsWellFormed() =>
        Path.Length is >= 1 and <= StrengthResults.MaxPath
        && Line >= 1
        && Before.Length <= StrengthResults.MaxLine
        && After.Length <= StrengthResults.MaxLine
        && !string.Equals(Before, After, StringComparison.Ordinal);

    /// <summary>The order survivors are listed in: ordinal by path, then by line.</summary>
    public static int Compare(StrengthSurvivor first, StrengthSurvivor second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        int byPath = string.CompareOrdinal(first.Path, second.Path);
        return byPath != 0 ? byPath : first.Line.CompareTo(second.Line);
    }
}
