using System.Globalization;
using System.Text;

namespace Ag1.Tools.Text;

/// <summary>
/// For an old text that does not occur (2026-12-11): the lines of the file nearest to it, chosen by how much each line resembles the
/// old text's first line, and what differs, said in a few words when that is cheap to compute. A weak model that is shown the lines
/// as they stand corrects its call without a read; one that is told only "does not occur" reads the file first, or goes to the shell.
/// </summary>
/// <remarks>
/// Resemblance is the Dice coefficient of the character pairs of the two lines, leading and trailing whitespace aside. It depends on
/// the text alone, so the advice is the same on every rebuild of the history; it is recorded in the receipt, never computed again.
/// </remarks>
internal static class EditNearest
{
    /// <summary>The most lines shown for one edit.</summary>
    public const int MaxLines = 12;

    /// <summary>The most characters of one line shown; a longer one is cut and marked.</summary>
    public const int MaxLineChars = 200;

    /// <summary>A line resembles another from this Dice coefficient up.</summary>
    private const double Threshold = 0.5;

    /// <summary>The longest stretch of a line said back in <see cref="Differs"/>.</summary>
    private const int MaxQuoted = 48;

    /// <summary>The nearest lines of <paramref name="text"/> to <paramref name="oldText"/> (both with line feeds), from 1; (0, null, null) when none resembles it.</summary>
    public static (int Line, string? Nearest, string? Differs) Find(string text, string oldText)
    {
        string[] wanted = oldText.Split('\n');
        if (wanted.Length > 1 && wanted[^1].Length == 0)
        {
            wanted = wanted[..^1];
        }

        int anchor = Array.FindIndex(wanted, static line => !string.IsNullOrWhiteSpace(line));
        if (anchor < 0)
        {
            return (0, null, null);
        }

        string[] lines = text.Split('\n');
        int[] sought = Pairs(wanted[anchor]);
        int best = -1;
        double bestScore = 0;
        double bestFollow = 0;
        for (int index = 0; index < lines.Length; index++)
        {
            double score = Dice(sought, wanted[anchor], lines[index]);
            if (score < Threshold || score < bestScore)
            {
                continue;
            }

            // Lines that resemble the first equally are told apart by the lines that follow them, so that a repeated line finds its place.
            double follow = Follow(lines, index, wanted, anchor);
            if (score > bestScore || follow > bestFollow)
            {
                (best, bestScore, bestFollow) = (index, score, follow);
            }
        }

        if (best < 0)
        {
            return (0, null, null);
        }

        int start = Math.Max(0, best - anchor);
        int count = Math.Clamp(wanted.Length, 1, MaxLines);
        count = Math.Min(count, lines.Length - start);
        if (start + count == lines.Length && lines[^1].Length == 0 && count > 1)
        {
            // The empty piece after a final line break is not a line of the file.
            count--;
        }

        var shown = new StringBuilder();
        for (int index = start; index < start + count; index++)
        {
            string line = lines[index].Length > MaxLineChars ? string.Concat(lines[index].AsSpan(0, MaxLineChars), " … [line cut]") : lines[index];
            shown.Append(CultureInfo.InvariantCulture, $"{index + 1,6}\t{line}\n");
        }

        return (start + 1, shown.ToString(), Differs(wanted, lines, start, text));
    }

    /// <summary>What differs between the old text and the file's lines from <paramref name="start"/>, in a few words; null when it is not cheap to say.</summary>
    private static string? Differs(string[] wanted, string[] lines, int start, string text)
    {
        int real = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        for (int index = 0; index < wanted.Length; index++)
        {
            int at = start + index;
            int number = at + 1;
            if (at >= real)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the old text goes on past the end of the file, which has {real} lines");
            }

            string want = wanted[index];
            string have = lines[at];
            if (string.Equals(want, have, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(want.TrimEnd(), have.TrimEnd(), StringComparison.Ordinal))
            {
                return have.Length > want.Length
                    ? string.Create(CultureInfo.InvariantCulture, $"line {number} of the file ends with whitespace ({Whitespace(have[want.TrimEnd().Length..])}) that the old text leaves out")
                    : string.Create(CultureInfo.InvariantCulture, $"the old text ends line {number} with whitespace ({Whitespace(want[have.TrimEnd().Length..])}) that the file does not have");
            }

            if (string.Equals(want.TrimStart(), have.TrimStart(), StringComparison.Ordinal))
            {
                return string.Create(CultureInfo.InvariantCulture, $"indentation: line {number} of the file starts with {Whitespace(Leading(have))}, the old text with {Whitespace(Leading(want))}");
            }

            if (string.Equals(Squash(want), Squash(have), StringComparison.Ordinal))
            {
                string[] unusual = [.. have.Where(static c => char.IsWhiteSpace(c) && c is not (' ' or '\t')).Distinct().Select(static c => string.Create(CultureInfo.InvariantCulture, $"U+{(int)c:X4}"))];
                return unusual.Length > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"spacing inside line {number}: the file has {string.Join(", ", unusual)} where the old text has a plain space or tab")
                    : string.Create(CultureInfo.InvariantCulture, $"spacing inside line {number}: the file has `{Cut(have.Trim())}`");
            }

            return Changed(want, have, number);
        }

        return null;
    }

    /// <summary>The words that differ in one line, when they are few; that the line differs otherwise.</summary>
    private static string Changed(string want, string have, int number)
    {
        List<string> wantWords = Words(want);
        List<string> haveWords = Words(have);
        int prefix = 0;
        while (prefix < wantWords.Count && prefix < haveWords.Count && string.Equals(wantWords[prefix], haveWords[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < wantWords.Count - prefix && suffix < haveWords.Count - prefix
            && string.Equals(wantWords[^(suffix + 1)], haveWords[^(suffix + 1)], StringComparison.Ordinal))
        {
            suffix++;
        }

        string wantMiddle = string.Concat(wantWords.Skip(prefix).Take(wantWords.Count - prefix - suffix)).Trim();
        string haveMiddle = string.Concat(haveWords.Skip(prefix).Take(haveWords.Count - prefix - suffix)).Trim();
        if (wantMiddle.Length > MaxQuoted || haveMiddle.Length > MaxQuoted)
        {
            return string.Create(CultureInfo.InvariantCulture, $"line {number} differs: the file has `{Cut(have.Trim())}`");
        }

        return (wantMiddle.Length, haveMiddle.Length) switch
        {
            (0, 0) => string.Create(CultureInfo.InvariantCulture, $"spacing inside line {number}: the file has `{Cut(have.Trim())}`"),
            (0, _) => string.Create(CultureInfo.InvariantCulture, $"line {number}: the file has {Quote(haveMiddle)} there, which the old text leaves out"),
            (_, 0) => string.Create(CultureInfo.InvariantCulture, $"line {number}: the old text has {Quote(wantMiddle)}, which the file does not have"),
            _ => string.Create(CultureInfo.InvariantCulture, $"line {number}: the file has {Quote(haveMiddle)} where the old text has {Quote(wantMiddle)}"),
        };
    }

    /// <summary>A line in words: runs of letters, digits and underscores, runs of whitespace, and every other character alone.</summary>
    private static List<string> Words(string line)
    {
        var words = new List<string>();
        int index = 0;
        while (index < line.Length)
        {
            int end = index + 1;
            if (char.IsLetterOrDigit(line[index]) || line[index] == '_')
            {
                while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] == '_'))
                {
                    end++;
                }
            }
            else if (char.IsWhiteSpace(line[index]))
            {
                while (end < line.Length && char.IsWhiteSpace(line[end]))
                {
                    end++;
                }
            }

            words.Add(line[index..end]);
            index = end;
        }

        return words;
    }

    /// <summary>A stretch of a line in backquotes, with any character that is not printable ASCII named by its code point.</summary>
    private static string Quote(string text)
    {
        string quoted = $"`{text}`";
        string[] unusual = [.. text.EnumerateRunes().Where(static rune => rune.Value is < 0x20 or > 0x7E).Distinct().Select(static rune => string.Create(CultureInfo.InvariantCulture, $"U+{rune.Value:X4}"))];
        return unusual.Length == 0 ? quoted : $"{quoted} ({string.Join(", ", unusual)})";
    }

    private static string Cut(string text) => text.Length > MaxQuoted * 2 ? string.Concat(text.AsSpan(0, MaxQuoted * 2), "…") : text;

    private static string Leading(string line) => line[..(line.Length - line.TrimStart().Length)];

    /// <summary>Whitespace in words, for example <c>4 spaces</c>, <c>1 tab</c> or <c>nothing</c>.</summary>
    private static string Whitespace(string whitespace)
    {
        if (whitespace.Length == 0)
        {
            return "nothing";
        }

        int spaces = whitespace.Count(static c => c == ' ');
        int tabs = whitespace.Count(static c => c == '\t');
        int other = whitespace.Length - spaces - tabs;
        var parts = new List<string>();
        if (tabs > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{tabs} tab{(tabs == 1 ? string.Empty : "s")}"));
        }

        if (spaces > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{spaces} space{(spaces == 1 ? string.Empty : "s")}"));
        }

        if (other > 0)
        {
            parts.Add(string.Join(", ", whitespace.Where(static c => c is not (' ' or '\t')).Distinct().Select(static c => string.Create(CultureInfo.InvariantCulture, $"U+{(int)c:X4}"))));
        }

        return string.Join(" and ", parts);
    }

    private static string Squash(string line) => string.Concat(line.Where(static c => !char.IsWhiteSpace(c)));

    /// <summary>How much the lines after <paramref name="index"/> resemble the old text's lines after its first.</summary>
    private static double Follow(string[] lines, int index, string[] wanted, int anchor)
    {
        double sum = 0;
        for (int offset = 1; anchor + offset < wanted.Length && offset < MaxLines && index + offset < lines.Length; offset++)
        {
            sum += Dice(Pairs(wanted[anchor + offset]), wanted[anchor + offset], lines[index + offset]);
        }

        return sum;
    }

    /// <summary>The Dice coefficient of the character pairs of two lines, leading and trailing whitespace aside; 1 for two equal lines.</summary>
    private static double Dice(int[] sought, string soughtLine, string line)
    {
        ReadOnlySpan<char> a = soughtLine.AsSpan().Trim();
        ReadOnlySpan<char> b = line.AsSpan().Trim();
        if (a.SequenceEqual(b))
        {
            return 1;
        }

        if (sought.Length == 0 || b.Length < 2 || b.Length > LineWindow.MaxLineBytes)
        {
            return 0;
        }

        int[] found = Pairs(line);
        int common = 0;
        int i = 0;
        int j = 0;
        while (i < sought.Length && j < found.Length)
        {
            if (sought[i] == found[j])
            {
                common++;
                i++;
                j++;
            }
            else if (sought[i] < found[j])
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return 2.0 * common / (sought.Length + found.Length);
    }

    /// <summary>The sorted character pairs of a line, leading and trailing whitespace aside.</summary>
    private static int[] Pairs(string line)
    {
        ReadOnlySpan<char> trimmed = line.AsSpan().Trim();
        if (trimmed.Length < 2)
        {
            return [];
        }

        int[] pairs = new int[trimmed.Length - 1];
        for (int index = 0; index < pairs.Length; index++)
        {
            pairs[index] = (trimmed[index] << 16) | trimmed[index + 1];
        }

        Array.Sort(pairs);
        return pairs;
    }
}
