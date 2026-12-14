using System.Text;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// One small change a strength check can make to a source file (2026-12-10): its file, the line it starts on, and the edits that make it, in
/// order and apart. <c>if (c)</c> made <c>if (!(c))</c> is two edits; every other change is one.
/// </summary>
/// <param name="Path">The file, relative to the workspace root, with <c>/</c> between its parts.</param>
/// <param name="Line">The line its first edit is on, counted from 1.</param>
/// <param name="Edits">The edits, in order of position.</param>
internal sealed record Mutation(string Path, int Line, IReadOnlyList<TextEdit> Edits)
{
    /// <summary>How long a line before or after a change is shown, at most, in characters.</summary>
    public const int ShownLine = 240;

    /// <summary>Where it starts in the file.</summary>
    public int Start => Edits[0].Start;

    /// <summary><paramref name="source"/> with this change made.</summary>
    public string Apply(string source)
    {
        var text = new StringBuilder(source.Length + 8);
        int at = 0;
        foreach (TextEdit edit in Edits)
        {
            text.Append(source, at, edit.Start - at).Append(edit.Replacement);
            at = edit.Start + edit.Length;
        }

        return text.Append(source, at, source.Length - at).ToString();
    }

    /// <summary>
    /// The line of its first edit before and after the change, without the line end and the white space around it, cut to
    /// <see cref="ShownLine"/> characters around the change when longer.
    /// </summary>
    public (string Before, string After) Lines(string source)
    {
        int lineStart = Start == 0 ? 0 : source.LastIndexOf('\n', Start - 1) + 1;
        int lineEnd = source.IndexOf('\n', Start);
        lineEnd = lineEnd < 0 ? source.Length : lineEnd;
        string before = source[lineStart..lineEnd];
        string after = new Mutation(Path, Line, [.. Edits.Where(edit => edit.Start <= lineEnd).Select(edit => edit with { Start = edit.Start - lineStart, Length = Math.Min(edit.Length, lineEnd - edit.Start) })])
            .Apply(before);
        return (Shown(before, Start - lineStart), Shown(after, Start - lineStart));
    }

    private static string Shown(string line, int at)
    {
        string trimmed = line.TrimEnd('\r').TrimEnd();
        int lead = trimmed.Length - trimmed.TrimStart().Length;
        trimmed = trimmed.TrimStart();
        if (trimmed.Length <= ShownLine)
        {
            return trimmed;
        }

        int from = Math.Clamp(at - lead - (ShownLine / 3), 0, trimmed.Length - ShownLine);
        return string.Concat(from > 0 ? "…" : string.Empty, trimmed.AsSpan(from, ShownLine), from + ShownLine < trimmed.Length ? "…" : string.Empty);
    }
}
