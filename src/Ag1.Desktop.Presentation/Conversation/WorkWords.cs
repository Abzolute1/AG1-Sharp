using System.Globalization;
using System.Text.Json;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The words of the work list (Session-v11, the owner's step list of 2026-12-03): each call as one plain sentence ("Read NOTES.md",
/// "Checked the working tree for other changes", "Added to-do · Create project structure"), and its state in a word when it did not
/// simply do its work; a group's line is <see cref="GroupWords"/>'s. A call that carries a one-line description of its own, as the model
/// wrote it, is said in those words; a command without one is said plainly (<see cref="CommandWords"/>).
/// </summary>
internal static class WorkWords
{
    /// <summary>The longest description or rendering a row takes before it is cut.</summary>
    private const int Longest = 120;

    /// <summary>What a call did, or does while it runs, in one sentence.</summary>
    public static string Sentence(ToolCallItem call) => Sentence(call.Tool, call.Summary, call.Arguments, call.IsRunning);

    /// <summary>What a call did, or does while <paramref name="running"/>, in one sentence.</summary>
    public static string Sentence(string tool, string summary, string arguments, bool running)
    {
        if (Description(arguments) is { } described)
        {
            return described;
        }

        string target = Cut(Target(tool, summary));
        return tool switch
        {
            "shell" => CommandWords.Of(summary.Length > 0 ? summary : Argument(arguments, "command") ?? string.Empty, running),
            "job" => (running ? "Starting " : "Started ") + Quoted(Argument(arguments, "command") ?? summary) + " in the background",
            "grep" => (running ? "Searching for " : "Searched for ") + Quoted(Argument(arguments, "pattern") ?? summary) + In(arguments),
            "find" => (running ? "Looking for " : "Looked for ") + Quoted(Argument(arguments, "glob") ?? summary) + In(arguments),
            "ls" => (running ? "Listing " : "Listed ") + (target.Length > 0 && !string.Equals(target, ".", StringComparison.Ordinal) ? target : "the folder"),
            "task" => Delegated(arguments, summary),
            "web_search" => (running ? "Searching the web for " : "Searched the web for ") + Quoted(summary),
            "todo" or "task_state" or "memory" => BookWords.Sentence(tool, arguments, running),
            _ => running ? ToolPhrases.Running(tool, target).TrimEnd('…') : ToolPhrases.Done(tool, target),
        };
    }

    /// <summary>A call's state in a word at the row's end, when it did not simply do its work; empty otherwise.</summary>
    public static string State(ToolCallItem call)
    {
        if (call.IsRunning)
        {
            return string.Empty;
        }

        return call.Outcome switch
        {
            "denied" => "Not allowed",
            "cancelled" => "Stopped",
            "refused" or "notRun" => "Not run",
            "failed" => "Failed",
            _ => call.Kind switch
            {
                "notice" => "Nothing found",
                "unavailable" => "Unavailable",
                "attention" => "Stopped by a limit",
                "failed" => "Failed",
                _ => string.Empty,
            },
        };
    }

    /// <summary>A time worked, as the app says durations: <c>38s</c>, <c>4 min</c>, <c>1 h 12 min</c>.</summary>
    public static string Short(long milliseconds) => Pages.Measures.Duration(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>A running time on a clock: <c>0:12</c>, <c>4:05</c>, <c>1:02:09</c>.</summary>
    public static string Clock(TimeSpan elapsed)
    {
        long seconds = Math.Max(0, (long)elapsed.TotalSeconds);
        return seconds < 3_600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 3_600}:{seconds % 3_600 / 60:00}:{seconds % 60:00}");
    }

    /// <summary>What a call acted on: its summary, a page's host and path for a fetch, the folder for a bare listing.</summary>
    public static string Target(string tool, string summary)
    {
        if (summary.Length == 0)
        {
            return string.Equals(tool, "ls", StringComparison.Ordinal) ? "." : string.Empty;
        }

        if (string.Equals(tool, "web_fetch", StringComparison.Ordinal) && Uri.TryCreate(summary, UriKind.Absolute, out Uri? page))
        {
            string host = page.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? page.Host[4..] : page.Host;
            return host + (page.AbsolutePath.Length > 1 ? page.AbsolutePath.TrimEnd('/') : string.Empty);
        }

        return summary.ReplaceLineEndings(" ");
    }

    /// <summary>The value of the string argument <paramref name="name"/>, or null when the arguments have none.</summary>
    public static string? Argument(string arguments, string name)
    {
        if (arguments.Length == 0 || arguments[0] != '{')
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(arguments);
            return document.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (JsonException)
        {
            // Arguments the Host cut are not whole JSON.
            return null;
        }
    }

    /// <summary>How many items the array argument <paramref name="name"/> holds; 0 when the arguments have none.</summary>
    public static int Count(string arguments, string name)
    {
        if (arguments.Length == 0 || arguments[0] != '{')
        {
            return 0;
        }

        try
        {
            using var document = JsonDocument.Parse(arguments);
            return document.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            // Arguments the Host cut are not whole JSON.
            return 0;
        }
    }

    /// <summary>The model's own one-line description of the call, as a sentence; null when it gave none.</summary>
    private static string? Description(string arguments) => Described(Argument(arguments, "description"));

    /// <summary>A description the model gave, as a row's sentence: one line, a capital first, no full stop; null when it is empty.</summary>
    public static string? Described(string? description)
    {
        string? described = description?.ReplaceLineEndings(" ").Trim().TrimEnd('.');
        return described is { Length: > 0 } words ? Cut(char.ToUpperInvariant(words[0]) + words[1..]) : null;
    }

    private static string Delegated(string arguments, string summary)
    {
        string profile = Argument(arguments, "profile") ?? string.Empty;
        string role = profile.Length > 0 ? char.ToUpperInvariant(profile[0]) + profile[1..] : "Agent";
        string asked = (Argument(arguments, "prompt") ?? summary).ReplaceLineEndings("\n").Split('\n')[0].Trim().TrimEnd('.');
        return Cut(asked.Length > 0 ? role + " · " + asked : role);
    }

    private static string In(string arguments) =>
        Argument(arguments, "path") is { Length: > 0 } path && !string.Equals(path, ".", StringComparison.Ordinal) ? " in " + Cut(path) : string.Empty;

    private static string Quoted(string text) => "“" + Cut(text.ReplaceLineEndings(" ")) + "”";

    internal static string Cut(string text) => text.Length <= Longest ? text : text[..(Longest - 1)] + "…";
}
