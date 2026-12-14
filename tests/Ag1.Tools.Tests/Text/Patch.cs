using System.Globalization;
using System.Text;

namespace Ag1.Tools.Tests.Text;

/// <summary>
/// Applies a unified diff the way <c>patch</c> does, checking every context and removed line against the old
/// text. Written independently of the code that produces diffs, so the two can only agree by being right.
/// </summary>
internal static class Patch
{
    private const string NoNewline = "\\ No newline at end of file";

    public static string Apply(string before, string diff)
    {
        List<string> old = SplitKeepingFeeds(before);
        string[] lines = diff.Split('\n');
        var result = new StringBuilder();
        int position = 0;
        for (int index = 2; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.StartsWith("@@ -", StringComparison.Ordinal))
            {
                string[] oldRange = line.Split(' ')[1][1..].Split(',');
                int start = int.Parse(oldRange[0], CultureInfo.InvariantCulture);
                int target = int.Parse(oldRange[1], CultureInfo.InvariantCulture) == 0 ? start : start - 1;
                while (position < target)
                {
                    result.Append(old[position++]);
                }
            }
            else if (line.Length > 0 && !string.Equals(line, NoNewline, StringComparison.Ordinal))
            {
                bool unterminated = index + 1 < lines.Length && string.Equals(lines[index + 1], NoNewline, StringComparison.Ordinal);
                string text = line[1..] + (unterminated ? string.Empty : "\n");
                if (line[0] != '+')
                {
                    Assert.Equal(old[position], text);
                    position++;
                }

                if (line[0] != '-')
                {
                    result.Append(text);
                }
            }
        }

        while (position < old.Count)
        {
            result.Append(old[position++]);
        }

        return result.ToString();
    }

    private static List<string> SplitKeepingFeeds(string text)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int feed = text.IndexOf('\n', start);
            int end = feed < 0 ? text.Length : feed + 1;
            lines.Add(text[start..end]);
            start = end;
        }

        return lines;
    }
}
