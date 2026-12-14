using System.Globalization;
using System.Text.Json;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What a step gave, read from the data its tool recorded (<c>conversation.result</c>, 2026-12-03): a command's end of output and how it
/// ended in words, a search's hits as file and line, a read's lines by number. The data is the tool's own JSON; a member it lacks is
/// read as absent, never guessed at, and data that is not whole JSON is said to be unreadable.
/// </summary>
internal static class WorkResults
{
    /// <summary>Whether a row of <paramref name="tool"/> opens to what it gave: a command, a search or a read.</summary>
    public static bool Reads(string tool) => tool is "shell" or "grep" or "find" or "read";

    /// <summary>What <paramref name="tool"/>'s recorded data <paramref name="text"/> says; null when it is not whole JSON.</summary>
    public static WorkResult? Of(string tool, string text)
    {
        if (text.Length == 0)
        {
            return WorkResult.Nothing;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            JsonElement data = document.RootElement;
            return data.ValueKind != JsonValueKind.Object ? null : tool switch
            {
                "shell" => Command(data),
                "grep" => Search(data),
                "find" => Found(data),
                "read" => Read(data),
                _ => WorkResult.Nothing,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static WorkResult Command(JsonElement data)
    {
        int? exit = data.TryGetProperty("exitCode", out JsonElement code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int number) ? number : null;
        string heading = exit switch
        {
            0 => "Finished",
            { } failed => string.Create(CultureInfo.CurrentCulture, $"Failed, exit code {failed}"),
            null when Flag(data, "timedOut") => "Stopped: it ran past its time limit",
            _ => "Stopped before it finished",
        };
        string tail = (Text(data, "tail") ?? string.Empty).ReplaceLineEndings("\n").TrimEnd('\n');
        IReadOnlyList<WorkResultLine> lines = tail.Length == 0 ? [] : [.. tail.Split('\n').Select(static line => new WorkResultLine(string.Empty, line))];
        string note = Joined(
            lines.Count == 0 ? "It wrote nothing." : Flag(data, "outputLimit") ? "It wrote more than a step keeps; the end of it shows here." : string.Empty,
            Text(data, "note") ?? string.Empty);
        return new WorkResult(heading, lines, note, Tail: true);
    }

    private static WorkResult Search(JsonElement data)
    {
        int searched = Number(data, "filesSearched");
        string truncated = Flag(data, "truncated") ? "The search stopped at its limit, so there may be more." : string.Empty;
        if (data.TryGetProperty("files", out JsonElement files) && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() > 0)
        {
            WorkResultLine[] found = [.. files.EnumerateArray().Select(static file => new WorkResultLine(Text(file, "file") ?? string.Empty, Number(file, "count") switch
            {
                0 => string.Empty,
                1 => "1 match",
                int many => string.Create(CultureInfo.CurrentCulture, $"{many} matches"),
            }))];
            return new WorkResult(Count(found.Length, "Found in 1 file", "Found in {0} files"), found, truncated);
        }

        var hits = new List<WorkResultLine>();
        var inFiles = new HashSet<string>(StringComparer.Ordinal);
        int matches = 0;
        if (data.TryGetProperty("matches", out JsonElement all) && all.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement match in all.EnumerateArray())
            {
                string file = Text(match, "file") ?? string.Empty;
                hits.Add(new WorkResultLine(string.Create(CultureInfo.InvariantCulture, $"{file}:{Number(match, "line")}"), Text(match, "text") ?? string.Empty));
                if (!Flag(match, "isContext"))
                {
                    matches++;
                    _ = inFiles.Add(file);
                }
            }
        }

        string heading = matches == 0
            ? Count(searched, "No matches in the 1 file searched", "No matches in {0} files searched")
            : Count(matches, "1 match", "{0} matches") + Count(inFiles.Count, " in 1 file", " in {0} files");
        return new WorkResult(heading, hits, truncated);
    }

    private static WorkResult Found(JsonElement data)
    {
        WorkResultLine[] paths = data.TryGetProperty("paths", out JsonElement all) && all.ValueKind == JsonValueKind.Array
            ? [.. all.EnumerateArray().Where(static path => path.ValueKind == JsonValueKind.String).Select(static path => new WorkResultLine(path.GetString()!, string.Empty))]
            : [];
        string heading = paths.Length == 0 ? "Nothing found" : Count(paths.Length, "1 file found", "{0} files found");
        return new WorkResult(heading, paths, Flag(data, "truncated") ? "The search stopped at its limit, so there may be more." : string.Empty);
    }

    private static WorkResult Read(JsonElement data)
    {
        // The lines come behind their numbers, as the read tool gives them: the number, a tab, the line.
        string text = (Text(data, "text") ?? string.Empty).TrimEnd('\n');
        WorkResultLine[] lines = text.Length == 0 ? [] : [.. text.Split('\n').Select(static line => line.IndexOf('\t', StringComparison.Ordinal) is int tab and >= 0
            ? new WorkResultLine(line[..tab].Trim(), line[(tab + 1)..])
            : new WorkResultLine(string.Empty, line))];
        int first = Number(data, "firstLine"), count = Number(data, "lineCount"), total = Number(data, "totalLines");
        string heading = count == 0 ? "The file is empty"
            : first <= 1 && count >= total ? Count(total, "Its only line", "All {0} lines")
            : string.Create(CultureInfo.CurrentCulture, $"Lines {first} to {first + count - 1} of {total}");
        return new WorkResult(heading, lines, Flag(data, "truncated") && count >= total ? "Some long lines were cut." : string.Empty);
    }

    private static string Count(int count, string one, string many) =>
        count == 1 ? one : string.Format(CultureInfo.CurrentCulture, many, count.ToString("N0", CultureInfo.CurrentCulture));

    private static string Joined(string first, string second) => first.Length == 0 ? second : second.Length == 0 ? first : first + " " + second;

    private static string? Text(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Number(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : 0;

    private static bool Flag(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
}
