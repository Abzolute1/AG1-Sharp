namespace Ag1.Tools.Text;

/// <summary>
/// Compares two texts line by line (Myers' algorithm). The result always turns the old lines into the new ones;
/// it is the shortest such script unless the texts differ in more than <see cref="MaxDistance"/> lines, where
/// the part between their common beginning and end is shown as removed and added whole.
/// </summary>
internal static class LineDiff
{
    /// <summary>The most differing lines for which the shortest script is searched.</summary>
    public const int MaxDistance = 1_000;

    public static List<DiffLine> Compute(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        int prefix = 0;
        while (prefix < before.Count && prefix < after.Count && string.Equals(before[prefix], after[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < before.Count - prefix && suffix < after.Count - prefix
            && string.Equals(before[before.Count - 1 - suffix], after[after.Count - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        var script = new List<DiffLine>(Math.Max(before.Count, after.Count));
        for (int index = 0; index < prefix; index++)
        {
            script.Add(new DiffLine(' ', index, index));
        }

        int[] a = Intern(before, prefix, before.Count - suffix, after, prefix, after.Count - suffix, out int[] b);
        script.AddRange(Middle(a, b).Select(line => line with
        {
            Before = line.Before < 0 ? -1 : line.Before + prefix,
            After = line.After < 0 ? -1 : line.After + prefix,
        }));
        for (int index = 0; index < suffix; index++)
        {
            script.Add(new DiffLine(' ', before.Count - suffix + index, after.Count - suffix + index));
        }

        return script;
    }

    /// <summary>Replaces each line of both ranges by a number that is equal exactly when the lines are.</summary>
    private static int[] Intern(IReadOnlyList<string> before, int beforeStart, int beforeEnd, IReadOnlyList<string> after, int afterStart, int afterEnd, out int[] b)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int[] a = new int[beforeEnd - beforeStart];
        for (int index = 0; index < a.Length; index++)
        {
            a[index] = IdOf(ids, before[beforeStart + index]);
        }

        b = new int[afterEnd - afterStart];
        for (int index = 0; index < b.Length; index++)
        {
            b[index] = IdOf(ids, after[afterStart + index]);
        }

        return a;
    }

    private static int IdOf(Dictionary<string, int> ids, string line)
    {
        if (!ids.TryGetValue(line, out int id))
        {
            id = ids.Count;
            ids.Add(line, id);
        }

        return id;
    }

    private static List<DiffLine> Middle(int[] a, int[] b)
    {
        List<DiffLine>? shortest = a.Length == 0 || b.Length == 0 ? null : Shortest(a, b);
        if (shortest is not null)
        {
            return shortest;
        }

        var whole = new List<DiffLine>(a.Length + b.Length);
        for (int index = 0; index < a.Length; index++)
        {
            whole.Add(new DiffLine('-', index, -1));
        }

        for (int index = 0; index < b.Length; index++)
        {
            whole.Add(new DiffLine('+', -1, index));
        }

        return whole;
    }

    /// <summary>The shortest edit script, or null when it is longer than <see cref="MaxDistance"/>.</summary>
    private static List<DiffLine>? Shortest(int[] a, int[] b)
    {
        int max = Math.Min(a.Length + b.Length, MaxDistance);
        int offset = max + 1;
        int[] furthest = new int[(2 * max) + 3];
        var trace = new List<int[]>();
        for (int distance = 0; distance <= max; distance++)
        {
            trace.Add((int[])furthest.Clone());
            for (int k = -distance; k <= distance; k += 2)
            {
                bool down = k == -distance || (k != distance && furthest[offset + k - 1] < furthest[offset + k + 1]);
                int x = down ? furthest[offset + k + 1] : furthest[offset + k - 1] + 1;
                int y = x - k;
                while (x < a.Length && y < b.Length && a[x] == b[y])
                {
                    x++;
                    y++;
                }

                furthest[offset + k] = x;
                if (x >= a.Length && y >= b.Length)
                {
                    return Backtrack(trace, offset, a.Length, b.Length);
                }
            }
        }

        return null;
    }

    private static List<DiffLine> Backtrack(List<int[]> trace, int offset, int x, int y)
    {
        var script = new List<DiffLine>(x + y);
        for (int distance = trace.Count - 1; distance >= 0; distance--)
        {
            int[] furthest = trace[distance];
            int k = x - y;
            bool down = k == -distance || (k != distance && furthest[offset + k - 1] < furthest[offset + k + 1]);
            int previousK = down ? k + 1 : k - 1;
            int previousX = furthest[offset + previousK];
            int previousY = previousX - previousK;
            while (x > previousX && y > previousY)
            {
                script.Add(new DiffLine(' ', --x, --y));
            }

            if (distance > 0)
            {
                script.Add(down ? new DiffLine('+', -1, previousY) : new DiffLine('-', previousX, -1));
            }

            x = previousX;
            y = previousY;
        }

        script.Reverse();
        return script;
    }
}
