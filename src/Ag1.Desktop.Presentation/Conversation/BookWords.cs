using System.Globalization;
using System.Text.Json;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The rows of the model's own bookkeeping, the to-do list, the task notes and memory (2026-12-04: "Added to-do · Create project
/// structure", never "Updated the todo list add"): what the call did to which item, in the item's own words where the arguments give
/// them, and never an id, an operation's name or a digest.
/// </summary>
internal static class BookWords
{
    /// <summary>What a call of <paramref name="tool"/> did, or does while <paramref name="running"/>, in one sentence.</summary>
    public static string Sentence(string tool, string arguments, bool running) => tool switch
    {
        "todo" => Todo(arguments, running),
        "task_state" => Notes(arguments, running),
        _ => Memory(arguments, running),
    };

    private static string Todo(string arguments, bool running)
    {
        switch (WorkWords.Argument(arguments, "op"))
        {
            case "add":
                IReadOnlyList<string> texts = Texts(arguments);
                return texts.Count switch
                {
                    0 => running ? "Adding a to-do" : "Added a to-do",
                    1 => (running ? "Adding to-do · " : "Added to-do · ") + WorkWords.Cut(texts[0]),
                    _ => string.Create(CultureInfo.CurrentCulture, $"{(running ? "Adding" : "Added")} {texts.Count} to-dos · ") + WorkWords.Cut(string.Join(", ", texts)),
                };
            case "update" when ToolKinds.Items(arguments) is > 1 and var many:
                return string.Create(CultureInfo.CurrentCulture, $"{(running ? "Updating" : "Updated")} {many} to-dos");
            case "update":
                string? text = WorkWords.Argument(arguments, "text");
                string done = WorkWords.Argument(arguments, "status") switch
                {
                    "done" => running ? "Checking off a to-do" : "Checked off a to-do",
                    "in_progress" => running ? "Starting a to-do" : "Started a to-do",
                    "cancelled" => running ? "Cancelling a to-do" : "Cancelled a to-do",
                    "open" => running ? "Reopening a to-do" : "Reopened a to-do",
                    _ when text is not null => running ? "Renaming a to-do" : "Renamed a to-do",
                    _ => running ? "Updating a to-do" : "Updated a to-do",
                };
                return text is { Length: > 0 } words ? done + " · " + WorkWords.Cut(words.ReplaceLineEndings(" ")) : done;
            case "list":
                return running ? "Reading the to-do list" : "Read the to-do list";
            default:
                return running ? "Updating the to-do list" : "Updated the to-do list";
        }
    }

    private static string Notes(string arguments, bool running)
    {
        string? statement = WorkWords.Argument(arguments, "statement");
        string With(string said) => statement is { Length: > 0 } words ? said + " · " + WorkWords.Cut(words.ReplaceLineEndings(" ")) : said;
        return WorkWords.Argument(arguments, "op") switch
        {
            "add" => With((running ? "Noting " : "Noted ") + Article(WorkWords.Argument(arguments, "kind") ?? "note")),
            "update" => With(running ? "Updating a note" : "Updated a note"),
            "resolve" => running ? "Settling a note" : "Settled a note",
            "supersede" => running ? "Replacing a note" : "Replaced a note",
            "set_focus" => (running ? "Setting the focus" : "Set the focus") + Focus(arguments),
            "get" => running ? "Reading the task notes" : "Read the task notes",
            _ => running ? "Updating the task notes" : "Updated the task notes",
        };
    }

    private static string Memory(string arguments, bool running)
    {
        string? text = WorkWords.Argument(arguments, "text");
        return WorkWords.Argument(arguments, "op") switch
        {
            "add" => (running ? "Remembering" : "Remembered") + (text is { Length: > 0 } words ? " · " + WorkWords.Cut(words.ReplaceLineEndings(" ")) : " something"),
            "update" => running ? "Updating a memory" : "Updated a memory",
            "archive" => running ? "Retiring a memory" : "Retired a memory",
            "list" => running ? "Reading memory" : "Read memory",
            _ => running ? "Checking memory" : "Checked memory",
        };
    }

    private static string Focus(string arguments) =>
        (WorkWords.Argument(arguments, "next_action") ?? WorkWords.Argument(arguments, "subgoal") ?? WorkWords.Argument(arguments, "objective")) is { Length: > 0 } focus
            ? " · " + WorkWords.Cut(focus.ReplaceLineEndings(" "))
            : string.Empty;

    private static string Article(string kind) => kind.Length > 0 && "aeiou".Contains(kind[0], StringComparison.Ordinal) ? "an " + kind : "a " + kind;

    /// <summary>The texts of the to-dos an add gives: its list's, else its one text.</summary>
    private static IReadOnlyList<string> Texts(string arguments)
    {
        if (WorkWords.Argument(arguments, "text") is { Length: > 0 } one)
        {
            return [one.ReplaceLineEndings(" ")];
        }

        if (arguments.Length == 0 || arguments[0] != '{')
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(arguments);
            return document.RootElement.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array
                ? [.. items.EnumerateArray()
                    .Select(static item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null)
                    .OfType<string>()
                    .Select(static text => text.ReplaceLineEndings(" "))]
                : [];
        }
        catch (JsonException)
        {
            // Arguments the Host cut are not whole JSON.
            return [];
        }
    }
}
