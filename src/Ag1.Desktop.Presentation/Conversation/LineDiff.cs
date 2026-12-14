using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// An edit's old text against its new one, line by line (the polish pass of 2026-12-03): the lines both keep are unchanged and said
/// quietly, each run of changes shows its removed lines and then its added ones, and a long unchanged run between two changes folds to
/// its first and last lines around a gap that says how many it hides. When the edit kept almost nothing, a whole rewrite, the diff
/// would be a wall of removed lines over a wall of added ones: it reads instead as one line that says what was replaced, then the new
/// text.
/// </summary>
internal static class LineDiff
{
    /// <summary>The unchanged lines kept on each side of a change; a longer run between two changes folds to a gap.</summary>
    public const int Context = 2;

    /// <summary>Above this many lines on either side, the lines are not matched: the old ones show removed and the new ones added.</summary>
    private const int Largest = 600;

    /// <summary>The diff lines of an edit from <paramref name="old"/> to <paramref name="now"/>.</summary>
    public static IReadOnlyList<DiffLine> Of(IReadOnlyList<string> old, IReadOnlyList<string> now)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(now);
        if (old.Count > Largest || now.Count > Largest)
        {
            return [.. old.Select(static line => new DiffLine(DiffLineKind.Removed, line)), .. now.Select(static line => new DiffLine(DiffLineKind.Added, line))];
        }

        List<DiffLine> lines = Matched(old, now);
        int kept = lines.Count(static line => line.Kind == DiffLineKind.Unchanged);
        if (old.Count > 0 && IsRewrite(old.Count, now.Count, kept))
        {
            string said = old.Count == 1 ? "Replaced 1 line with these " : string.Create(CultureInfo.CurrentCulture, $"Replaced {old.Count} lines with these ");
            return [new DiffLine(DiffLineKind.Note, said + (now.Count == 1 ? "1" : now.Count.ToString(CultureInfo.CurrentCulture))), .. now.Select(static line => new DiffLine(DiffLineKind.Added, line))];
        }

        return Folded(lines);
    }

    /// <summary>Whether an edit that kept <paramref name="kept"/> lines rewrote the passage: four lines or more, under a quarter of them kept.</summary>
    public static bool IsRewrite(int old, int now, int kept) => Math.Max(old, now) >= 4 && kept * 4 < Math.Max(old, now);

    /// <summary>Every line in order, by the longest run of lines both keep.</summary>
    private static List<DiffLine> Matched(IReadOnlyList<string> old, IReadOnlyList<string> now)
    {
        // The length of the longest common run of the tails from each pair of positions.
        int[][] longest = [.. Enumerable.Range(0, old.Count + 1).Select(_ => new int[now.Count + 1])];
        for (int i = old.Count - 1; i >= 0; i--)
        {
            for (int j = now.Count - 1; j >= 0; j--)
            {
                longest[i][j] = string.Equals(old[i], now[j], StringComparison.Ordinal) ? longest[i + 1][j + 1] + 1 : Math.Max(longest[i + 1][j], longest[i][j + 1]);
            }
        }

        var lines = new List<DiffLine>(old.Count + now.Count);
        var added = new List<DiffLine>();
        (int a, int b) = (0, 0);
        while (a < old.Count || b < now.Count)
        {
            if (a < old.Count && b < now.Count && string.Equals(old[a], now[b], StringComparison.Ordinal))
            {
                lines.AddRange(added);
                added.Clear();
                lines.Add(new DiffLine(DiffLineKind.Unchanged, old[a]));
                (a, b) = (a + 1, b + 1);
            }
            else if (b >= now.Count || (a < old.Count && longest[a + 1][b] >= longest[a][b + 1]))
            {
                // A run of changes shows its removed lines first, then its added ones.
                lines.Add(new DiffLine(DiffLineKind.Removed, old[a++]));
            }
            else
            {
                added.Add(new DiffLine(DiffLineKind.Added, now[b++]));
            }
        }

        lines.AddRange(added);
        return lines;
    }

    /// <summary>Folds each unchanged run longer than twice <see cref="Context"/> to its ends and a gap that says how many lines it hides.</summary>
    private static List<DiffLine> Folded(List<DiffLine> lines)
    {
        var folded = new List<DiffLine>(lines.Count);
        int index = 0;
        while (index < lines.Count)
        {
            if (lines[index].Kind != DiffLineKind.Unchanged)
            {
                folded.Add(lines[index++]);
                continue;
            }

            int end = index;
            while (end < lines.Count && lines[end].Kind == DiffLineKind.Unchanged)
            {
                end++;
            }

            int before = index == 0 ? 0 : Context;
            int after = end == lines.Count ? 0 : Context;
            int run = end - index;
            if (run <= before + after + 1)
            {
                folded.AddRange(lines.Skip(index).Take(run));
            }
            else
            {
                folded.AddRange(lines.Skip(index).Take(before));
                int hidden = run - before - after;
                folded.Add(new DiffLine(DiffLineKind.Gap, hidden == 1 ? "1 unchanged line" : string.Create(CultureInfo.CurrentCulture, $"{hidden:N0} unchanged lines")));
                folded.AddRange(lines.Skip(end - after).Take(after));
            }

            index = end;
        }

        return folded;
    }
}
