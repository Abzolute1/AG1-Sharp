using System.Globalization;
using System.Text;

namespace Ag1.Tools.Text;

/// <summary>
/// Writes the change from one text to another as a unified diff with three lines of context. A carriage return
/// is part of its line, so a change of line endings shows as changed lines; a text that does not end with a
/// line feed is marked the way <c>diff</c> marks it.
/// </summary>
public static class UnifiedDiff
{
    private const int Context = 3;
    private const string NoNewline = "\\ No newline at end of file";

    // Marks the last line of a text that does not end with a line feed, so that it differs from the same line
    // followed by one. A line cannot contain this character: lines are split at it.
    private const char Unterminated = '\n';

    /// <summary>
    /// The diff that turns <paramref name="before"/> into <paramref name="after"/>; <paramref name="before"/>
    /// null means the file is created. Empty when nothing changes.
    /// </summary>
    public static string Create(string path, string? before, string after)
    {
        List<string> oldLines = Split(before ?? string.Empty);
        List<string> newLines = Split(after);
        List<DiffLine> script = LineDiff.Compute(oldLines, newLines);
        if (before is not null && script.TrueForAll(static line => line.Kind == ' '))
        {
            return string.Empty;
        }

        string name = path.Replace('\\', '/');
        var diff = new StringBuilder();
        diff.Append(before is null ? "--- /dev/null" : "--- a/" + name).Append('\n').Append("+++ b/").Append(name).Append('\n');
        int index = 0;
        while (NextChange(script, index) is { } change)
        {
            int start = Math.Max(change - Context, index);
            int end = HunkEnd(script, change);
            AppendHunk(diff, script, start, end, oldLines, newLines);
            index = end;
        }

        return diff.ToString();
    }

    private static List<string> Split(string text)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int feed = text.IndexOf('\n', start);
            if (feed < 0)
            {
                lines.Add(text[start..] + Unterminated);
                break;
            }

            lines.Add(text[start..feed]);
            start = feed + 1;
        }

        return lines;
    }

    private static int? NextChange(List<DiffLine> script, int from)
    {
        for (int index = from; index < script.Count; index++)
        {
            if (script[index].Kind != ' ')
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>A hunk goes on while the next change is within two contexts of the last one, then takes one context more.</summary>
    private static int HunkEnd(List<DiffLine> script, int firstChange)
    {
        int lastChange = firstChange;
        for (int index = firstChange + 1; index < script.Count && index - lastChange <= 2 * Context; index++)
        {
            if (script[index].Kind != ' ')
            {
                lastChange = index;
            }
        }

        return Math.Min(lastChange + 1 + Context, script.Count);
    }

    private static void AppendHunk(StringBuilder diff, List<DiffLine> script, int start, int end, List<string> oldLines, List<string> newLines)
    {
        int oldCount = 0;
        int newCount = 0;
        int oldStart = 0;
        int newStart = 0;
        for (int index = start; index < end; index++)
        {
            DiffLine line = script[index];
            oldStart = oldCount == 0 && line.Before >= 0 ? line.Before + 1 : oldStart;
            newStart = newCount == 0 && line.After >= 0 ? line.After + 1 : newStart;
            oldCount += line.Kind == '+' ? 0 : 1;
            newCount += line.Kind == '-' ? 0 : 1;
        }

        // A side without lines names the line before the hunk, as diff does.
        oldStart = oldCount == 0 ? LinesBefore(script, start, static line => line.Before) : oldStart;
        newStart = newCount == 0 ? LinesBefore(script, start, static line => line.After) : newStart;
        diff.Append(CultureInfo.InvariantCulture, $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@").Append('\n');
        for (int index = start; index < end; index++)
        {
            DiffLine line = script[index];
            string text = line.Kind == '+' ? newLines[line.After] : oldLines[line.Before];
            bool unterminated = text.EndsWith(Unterminated);
            diff.Append(line.Kind).Append(unterminated ? text.AsSpan(0, text.Length - 1) : text).Append('\n');
            if (unterminated)
            {
                diff.Append(NoNewline).Append('\n');
            }
        }
    }

    private static int LinesBefore(List<DiffLine> script, int start, Func<DiffLine, int> side)
    {
        for (int index = start - 1; index >= 0; index--)
        {
            if (side(script[index]) >= 0)
            {
                return side(script[index]) + 1;
            }
        }

        return 0;
    }
}
