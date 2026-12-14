namespace Ag1.Kernel.Goals;

/// <summary>A specification file of a goal and what of it the goal has read (2026-12-10).</summary>
/// <param name="Path">The file.</param>
/// <param name="Lines">How many lines it had when the goal started.</param>
/// <param name="Missing">The ranges of its lines not read in the goal, in order.</param>
/// <param name="Text">The text of each line that was read, by its number.</param>
internal sealed record SpecReading(string Path, int Lines, IReadOnlyList<(int First, int Last)> Missing, IReadOnlyDictionary<int, string> Text);
