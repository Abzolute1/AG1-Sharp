using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The form a large result takes when it arrives (context pass 2B): its head, a map of the lines that matter in between, its tail, each
/// line with its number, and the one call that reads any part. It is worded once from the stored text of the result's artifact and stored
/// (CV-8); the artifact holds every byte of the result, so nothing is lost (CV-2).
/// </summary>
internal static class ShapedText
{
    /// <summary>The first line of the form.</summary>
    public const string Header = "[large result: part of it is shown here; the whole is stored]";

    /// <summary>At most this many lines, and this many UTF-16 units, of the start.</summary>
    public const int HeadLines = 40, HeadUnits = 2_000;

    /// <summary>At most this many lines, and this many UTF-16 units, of the end.</summary>
    public const int TailLines = 20, TailUnits = 1_200;

    /// <summary>At most this many lines of the map, each cut at <see cref="LineUnits"/>.</summary>
    public const int MapLines = 12, LineUnits = 240;

    /// <summary>The words of a line that signals a failure or a warning; none is longer than nine characters.</summary>
    internal static readonly string[] SignalWords = ["error", "fail", "exception", "fatal", "panic", "traceback", "assert", "warning", "denied", "not found"];

    private static readonly string[] Structure =
        ["#", "class ", "interface ", "struct ", "enum ", "record ", "def ", "function ", "fn ", "func ", "namespace ", "module ", "impl ", "export ", "public ", "internal ", "protected ", "private ", "static ", "async ", "type ", "const "];

    /// <summary>The shaped form of <paramref name="source"/>, whose text is the artifact's.</summary>
    public static string For(StubSource source)
    {
        string text = source.Text ?? string.Empty;
        // Lines as a read by lines counts them: a final line break ends the last line and starts none.
        string[] lines = (text.EndsWith('\n') ? text[..^1] : text).Split('\n');
        // A command's line shows what a terminal shows last of it (2026-12-11); its map is found in all it wrote.
        Func<int, string> line = Command(source.Tool) ? index => Domain.Tools.OutputText.Overwritten(lines[index]) : index => lines[index];
        return lines.Length < 3
            ? Long(Top(source, lines.Length), source, text)
            : Lines(Top(source, lines.Length), source, lines.Length, line, (from, to) => Map(lines, from, to, source.Tool));
    }

    /// <summary>Whether <paramref name="tool"/> runs a command, whose output a terminal would show: <c>shell</c>, <c>job</c>, <c>check</c>.</summary>
    internal static bool Command(string tool) => tool is "shell" or "job" or "check";

    /// <summary>
    /// The shaped form of a text of <paramref name="count"/> lines that is not held whole (2026-12-11: a command's saved output, including
    /// older logs up to 64 MiB): <paramref name="line"/> gives each line the form shows, at least its first <see cref="ShapedStream.KeptUnits"/> units,
    /// and <paramref name="map"/> the map of the lines between two. With <paramref name="text"/> for a text of fewer than three lines,
    /// its start and its end. Worded exactly as <see cref="For(StubSource)"/> words the whole text.
    /// </summary>
    internal static string For(StubSource source, int count, Func<int, string> line, Func<int, int, int[]> map, string text) =>
        count < 3 ? Long(Top(source, count), source, text) : Lines(Top(source, count), source, count, line, map);

    /// <summary>The lines above the parts: what the form is and where its whole is.</summary>
    private static StringBuilder Top(StubSource source, int count)
    {
        var form = new StringBuilder(source.OutputTruncated ? "[partial output from the start of the command log]" : Header).Append('\n');
        form.Append("artifact: ").Append(source.ArtifactId).Append('\n');
        form.Append("tool: ").Append(source.Tool).Append('\n');
        form.Append(CultureInfo.InvariantCulture, $"size: {source.Bytes} bytes in {count} lines\n");
        if (source.FileReference is { } file)
        {
            form.Append("source: ").Append(file).Append(source.LineRange is { } range ? " lines " + range : string.Empty).Append('\n');
        }

        return form;
    }

    /// <summary>A result of many lines: head, map, tail by line.</summary>
    private static string Lines(StringBuilder form, StubSource source, int count, Func<int, string> lines, Func<int, int, int[]> mapOf)
    {
        int head = Take(lines, count, 0, 1, HeadLines, HeadUnits);
        int tail = Math.Min(Take(lines, count, count - 1, -1, TailLines, TailUnits), count - head);
        form.Append(CultureInfo.InvariantCulture, $"head, lines 1 to {head}:\n");
        int? firstCut = Numbered(form, lines, 0, head);
        int[] map = mapOf(head, count - tail);
        if (map.Length > 0)
        {
            form.Append(CultureInfo.InvariantCulture, $"map of lines {head + 1} to {count - tail} (not shown above or below):\n");
            foreach (int index in map)
            {
                _ = Numbered(form, lines, index, index + 1);
            }
        }

        if (tail > 0)
        {
            form.Append(CultureInfo.InvariantCulture, $"tail, lines {count - tail + 1} to {count}:\n");
            int? tailCut = Numbered(form, lines, count - tail, count);
            firstCut ??= tailCut;
        }

        // A short log can be large because of a single long line. When there is no gap,
        // point back to the first cut line, never to a nonexistent line after the log.
        bool gap = head + tail < count;
        int next = gap ? head + 1 : firstCut ?? 1;
        int last = gap ? Math.Min(count - tail, head + 200) : firstCut ?? count;
        return form.Append(CultureInfo.InvariantCulture, $"To read any part in one call: artifact with op read, id {source.ArtifactId} and lines \"{next}-{last}\"; to find text in it: op search with this id and a distinctive word.\n").ToString();
    }

    /// <summary>A result of one or two very long lines: its start and its end by characters.</summary>
    private static string Long(StringBuilder form, StubSource source, string text)
    {
        int head = Cut(text, HeadUnits);
        int tail = Math.Max(head, text.Length - TailUnits);
        tail += tail < text.Length && char.IsLowSurrogate(text[tail]) ? 1 : 0;
        // Shown as a terminal would (2026-12-11): a progress bar's last state, no escape sequences, a run of control characters one mark.
        Func<string, string> shown = Command(source.Tool) ? Domain.Tools.OutputText.Terminal : Domain.Tools.OutputText.Clean;
        form.Append("start:\n").Append(shown(text[..head])).Append('\n');
        if (tail < text.Length)
        {
            form.Append("end:\n").Append(shown(text[tail..])).Append('\n');
        }

        return form.Append(CultureInfo.InvariantCulture, $"To read any part in one call: artifact with op read, id {source.ArtifactId} and an offset in bytes; to find text in it: op search with this id and a distinctive word.\n").ToString();
    }

    /// <summary>How many lines from <paramref name="start"/> in direction <paramref name="step"/> fit both limits; at least one.</summary>
    private static int Take(Func<int, string> lines, int count, int start, int step, int most, int units)
    {
        int taken = 0;
        int used = 0;
        for (int index = start; index >= 0 && index < count && taken < most; index += step)
        {
            used += Math.Min(lines(index).Length, LineUnits) + 8;
            if (taken > 0 && used > units)
            {
                break;
            }

            taken++;
        }

        return taken;
    }

    /// <summary>
    /// The lines between <paramref name="from"/> and <paramref name="to"/> worth naming: those that signal a failure or a warning first, then
    /// those that open a section or a declaration; at most <see cref="MapLines"/>, in the order they stand.
    /// </summary>
    private static int[] Map(string[] lines, int from, int to, string tool)
    {
        var signals = new List<int>();
        var structure = new List<int>();
        for (int index = from; index < to; index++)
        {
            string line = lines[index];
            if (Signals(line))
            {
                signals.Add(index);
            }
            else if (!Command(tool) && line.Length > 0 && !char.IsWhiteSpace(line[0]) && Structure.Any(start => line.StartsWith(start, StringComparison.Ordinal)))
            {
                structure.Add(index);
            }
        }

        return Chosen(signals, structure);
    }

    /// <summary>Whether <paramref name="text"/> names a failure or a warning: a line of the map, as a tool's own output speaks.</summary>
    internal static bool Signals(ReadOnlySpan<char> text)
    {
        foreach (string signal in SignalWords)
        {
            if (text.Contains(signal, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The lines of the map, from the signal lines and the section lines in order: at most <see cref="MapLines"/>.</summary>
    internal static int[] Chosen(List<int> signals, List<int> structure)
    {
        // Of many signals the last ones matter most in a log; of many sections, the first ones show the shape.
        IEnumerable<int> chosen = signals.Count >= MapLines ? signals.Skip(signals.Count - MapLines) : signals.Concat(structure.Take(MapLines - signals.Count));
        return [.. chosen.Order()];
    }

    /// <summary>Append the numbered lines and return the first clipped line number, if any.</summary>
    private static int? Numbered(StringBuilder form, Func<int, string> lines, int from, int to)
    {
        int? firstCut = null;
        for (int index = from; index < to; index++)
        {
            // Shown as a terminal would: without escape sequences, a run of control characters one mark; never longer (2026-12-11).
            string line = Domain.Tools.OutputText.Clean(lines(index).TrimEnd('\r'));
            form.Append((index + 1).ToString(CultureInfo.InvariantCulture)).Append("| ");
            if (line.Length > LineUnits)
            {
                firstCut ??= index + 1;
                form.Append(line.AsSpan(0, Cut(line, LineUnits))).Append(" [line cut]");
            }
            else
            {
                form.Append(line);
            }

            form.Append('\n');
        }

        return firstCut;
    }

    /// <summary>A cut at <paramref name="units"/> that does not fall between the halves of a character.</summary>
    private static int Cut(string text, int units) =>
        text.Length <= units ? text.Length : char.IsHighSurrogate(text[units - 1]) ? units - 1 : units;
}
