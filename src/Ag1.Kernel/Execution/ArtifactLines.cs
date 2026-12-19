using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Execution;

/// <summary>
/// <c>artifact read</c> by lines (context pass 2B; audit X2): any part of a stored result in one call, each line with its number, with
/// what part of what it is and the call that reads the next part. The answer names the bytes it shows too, so a part read back is linked
/// to the artifact it came from, as a page read by offset is. An artifact never changes, so a range read now reads the same later, after
/// any rewrite of the conversation.
/// </summary>
internal static class ArtifactLines
{
    /// <summary>The most lines one read returns, and the next part's length when none is asked.</summary>
    public const int MostLines = 400, NextLines = 200;

    /// <summary>The most bytes of text one read returns.</summary>
    public const int MostBytes = 32_768;

    internal const int MinimumSlice = 256;

    internal static int Smaller(int bytes) => Math.Max(MinimumSlice, bytes * 3 / 4);

    /// <summary>
    /// Lines <paramref name="range"/> (<c>"120"</c> or <c>"120-180"</c>) of <paramref name="artifact"/>, whose content is <paramref name="content"/>,
    /// at most <paramref name="mostBytes"/> bytes of them: the session's page, so that a part read back stays whole in the conversation (row
    /// D-P8-96), as a page read by offset does. The answer names the part it holds and the lines to read next.
    /// </summary>
    /// <exception cref="ToolException">The range is not one, or starts past the artifact's end.</exception>
    public static JsonElement Read(ArtifactRecorded artifact, byte[] content, string range, int mostBytes = MostBytes, Func<string, bool>? fits = null)
    {
        mostBytes = Math.Clamp(mostBytes, 1, MostBytes);
        (int first, int? asked) = Parse(range);
        List<int> starts = Starts(content);
        int total = starts.Count;
        if (first > total)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, string.Create(CultureInfo.InvariantCulture, $"Artifact {artifact.ArtifactId} has {total} lines; line {first} is past its end."));
        }

        int last = Math.Min(total, Math.Min(asked ?? (first + NextLines - 1), first + MostLines - 1));
        int start = starts[first - 1];
        int end;
        string text;
        while (true)
        {
            while (last > first && End(starts, content, last) - start > mostBytes)
            {
                last--;
            }

            // A single line longer than one read is shown in part. Resume at a whole UTF-8 character.
            end = start + Math.Min(End(starts, content, last) - start, mostBytes);
            while (end < content.Length && end > start && (content[end] & 0xC0) == 0x80)
            {
                end--;
            }

            text = Numbered(content, start, end, first, last);
            if (fits is null || end - start <= MinimumSlice || fits(text))
            {
                break;
            }

            mostBytes = Smaller(end - start);
        }

        return CognitionJson.Build(writer =>
        {
            writer.WriteString("artifact", artifact.ArtifactId.ToString());
            writer.WriteNumber("offset", start);
            writer.WriteNumber("bytes", end - start);
            writer.WriteNumber("total", content.Length);
            if (end < content.Length)
            {
                writer.WriteNumber("next", end);
            }
            else
            {
                writer.WriteNull("next");
            }

            writer.WriteString("lines", string.Create(CultureInfo.InvariantCulture, $"{first}-{last}"));
            writer.WriteNumber("totalLines", total);
            if (end < End(starts, content, last))
            {
                writer.WriteBoolean("partialLine", true);
            }
            else if (last < total)
            {
                writer.WriteString("nextLines", string.Create(CultureInfo.InvariantCulture, $"{last + 1}-{Math.Min(total, last + NextLines)}"));
            }

            writer.WriteString("text", text);
        });
    }

    private static string Numbered(byte[] content, int start, int end, int first, int last)
    {
        var text = new StringBuilder();
        string[] lines = Encoding.UTF8.GetString(content, start, end - start).Split('\n');
        for (int index = 0; index < lines.Length && first + index <= last; index++)
        {
            text.Append((first + index).ToString(CultureInfo.InvariantCulture)).Append("| ").Append(lines[index].TrimEnd('\r')).Append('\n');
        }

        return text.ToString();
    }

    private static (int First, int? Last) Parse(string range)
    {
        string[] parts = range.Split('-');
        if (parts.Length is 1 or 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first) && first >= 1
            && (parts.Length == 1 || (int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int last) && last >= first)))
        {
            return (first, parts.Length == 1 ? null : int.Parse(parts[1], CultureInfo.InvariantCulture));
        }

        throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "lines is a range such as \"120-180\", or the line to start at, counted from 1.");
    }

    /// <summary>Where each line begins; a last line without a line break counts, an empty artifact has none.</summary>
    private static List<int> Starts(byte[] content)
    {
        var starts = new List<int>();
        for (int at = 0; at < content.Length; at++)
        {
            if (at == 0 || content[at - 1] == (byte)'\n')
            {
                starts.Add(at);
            }
        }

        return starts;
    }

    /// <summary>The byte after line <paramref name="line"/> and its line break.</summary>
    private static int End(List<int> starts, byte[] content, int line) => line < starts.Count ? starts[line] : content.Length;
}
