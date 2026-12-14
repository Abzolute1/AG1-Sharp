using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The words of the running line for a tool (D-P8-65; the owner, 2026-12-04): what a running call does ("Running the tests", "Reading
/// main.js"), what several quick calls of one kind in a row do, counted ("Adding to-dos · 7 of 11"), and what the model is writing
/// while it writes a call ("Writing index.html · 48 KB", "Preparing a command"). The words name only the tool and what its arguments
/// aim at; a long target is cut in the middle, keeping the file name. Every tool has words, a tool the desktop does not know a plain
/// generic one.
/// </summary>
internal static class LivePhrases
{
    /// <summary>The most characters of a target the line shows.</summary>
    public const int Longest = 64;

    /// <summary>What a running <paramref name="call"/> does, in the present.</summary>
    public static string Running(ToolCallItem call)
    {
        string kind = ToolKinds.Of(call.Tool, call.Arguments);
        string Aimed(string member) => WorkWords.Argument(call.Arguments, member) is { Length: > 0 } given ? given : call.Summary;
        string Named(string member, string none) => Aimed(member) is { Length: > 0 } path ? Shorten(GroupWords.Name(path)) : none;
        string Quoted(string member, string none) => Aimed(member) is { Length: > 0 } words ? "“" + Shorten(words.ReplaceLineEndings(" ")) + "”" : none;
        return kind switch
        {
            ToolKinds.Read => "Reading " + Named("path", "a file"),
            ToolKinds.Write => "Writing " + Named("path", "a file"),
            ToolKinds.Edit => "Editing " + Named("path", "a file"),
            ToolKinds.Run => CommandWords.Of(Shorten(FirstLine(Aimed("command"))), running: true),
            ToolKinds.Job => Aimed("command") is { Length: > 0 } job ? "Starting " + Shorten(FirstLine(job)) + " in the background" : "Starting a background job",
            ToolKinds.Search => call.Tool is "find" ? "Looking for " + Quoted("glob", "files") : "Searching for " + Quoted("pattern", "text"),
            ToolKinds.List => Aimed("path") is { Length: > 0 } folder && !string.Equals(folder, ".", StringComparison.Ordinal) ? "Listing " + Shorten(folder) : "Listing the folder",
            ToolKinds.Web => Aimed("query") is { Length: > 0 } query ? "Searching the web for " + Shorten(query.ReplaceLineEndings(" ")) : "Searching the web",
            ToolKinds.Page => Aimed("url") is { Length: > 0 } url ? "Fetching " + Host(url) : "Fetching a page",
            ToolKinds.Download => "Downloading " + Named("path", "an image"),
            ToolKinds.TodoAdd => ToolKinds.Items(call.Arguments) is > 1 and var items ? string.Create(CultureInfo.CurrentCulture, $"Adding {items} to-dos") : "Adding a to-do",
            ToolKinds.Memory or ToolKinds.Notes => BookWords.Sentence(call.Tool, call.Arguments, running: true),
            ToolKinds.Preview => Aimed("target") is { Length: > 0 } page ? "Opening " + Shorten(page) + " in the preview" : "Checking the preview",
            ToolKinds.Mockup => Aimed("name") is { Length: > 0 } mockup ? "Drawing mockup " + Shorten(mockup) : "Drawing a mockup",
            _ => Plain(kind, call.Tool),
        };
    }

    /// <summary>
    /// What a run of quick calls of one <paramref name="kind"/> does, the <paramref name="at"/>th of them running: the head, and the count
    /// ("7 of 11" when <paramref name="total"/> is known, "7" otherwise).
    /// </summary>
    public static (string Head, string Detail) Counted(string kind, string tool, int at, int? total)
    {
        string count = total is { } all
            ? string.Create(CultureInfo.CurrentCulture, $"{at} of {all}")
            : at.ToString(CultureInfo.CurrentCulture);
        return kind switch
        {
            ToolKinds.Read when total is { } files => (string.Create(CultureInfo.CurrentCulture, $"Reading {files} files"), string.Empty),
            ToolKinds.Read => ("Reading files", count),
            ToolKinds.Write => ("Writing files", count),
            ToolKinds.Edit => ("Editing files", count),
            ToolKinds.Run => ("Running commands", count),
            ToolKinds.Job => ("Starting background jobs", count),
            ToolKinds.Search => ("Searching the files", count),
            ToolKinds.List => ("Listing folders", count),
            ToolKinds.Web => ("Searching the web", count),
            ToolKinds.Page => ("Fetching pages", count),
            ToolKinds.Download => ("Downloading images", count),
            ToolKinds.Agent => ("Running agents", count),
            ToolKinds.TodoAdd => ("Adding to-dos", count),
            ToolKinds.TodoUpdate => ("Updating to-dos", count),
            ToolKinds.Preview => ("Checking the preview", count),
            ToolKinds.Mockup => ("Drawing mockups", count),
            _ => (Plain(kind, tool), count),
        };
    }

    /// <summary>
    /// What the model is writing: a call of <paramref name="tool"/> aimed at <paramref name="target"/> (null while unknown), with
    /// <paramref name="chars"/> characters written, the <paramref name="run"/>th call of that tool in a row.
    /// </summary>
    public static (string Head, string Detail) Drafting(string tool, string? target, long chars, int run)
    {
        string kind = tool is "todo"
            ? target switch
            {
                "add" => ToolKinds.TodoAdd,
                "update" => ToolKinds.TodoUpdate,
                "list" => ToolKinds.TodoList,
                _ => ToolKinds.Todo,
            }
            : ToolKinds.Of(tool, string.Empty);
        if (run > 1)
        {
            return Counted(kind, tool, run, total: null);
        }

        string head = tool switch
        {
            "write" => "Writing " + (target is { Length: > 0 } written ? Shorten(GroupWords.Name(written)) : "a file"),
            "edit" => "Editing " + (target is { Length: > 0 } edited ? Shorten(GroupWords.Name(edited)) : "a file"),
            "shell" or "job" => "Preparing a command",
            "task" => "Preparing an agent",
            "todo" => string.Equals(kind, ToolKinds.TodoAdd, StringComparison.Ordinal) ? "Adding to-dos" : string.Equals(kind, ToolKinds.TodoUpdate, StringComparison.Ordinal) ? "Updating to-dos" : Plain(kind, tool),
            _ => Running(new ToolCallItem(string.Empty, string.Empty, tool, target ?? string.Empty, string.Empty, "running", null)),
        };
        return (head, tool is "write" or "edit" ? Size(chars) : string.Empty);
    }

    /// <summary>
    /// A size of arguments as a person reads it: "48 KB", "1.2 MB"; empty below a kilobyte, which is written at once. Figures in the
    /// invariant form, as Settings writes its sizes.
    /// </summary>
    public static string Size(long chars) => chars switch
    {
        < 1_024 => string.Empty,
        < 1_024 * 1_024 => string.Create(CultureInfo.InvariantCulture, $"{chars / 1_024} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{chars / (1_024.0 * 1_024):0.0} MB"),
    };

    /// <summary>
    /// <paramref name="text"/> at most <see cref="Longest"/> characters: cut in the middle with an ellipsis, a path keeping its file
    /// name whole when it can.
    /// </summary>
    public static string Shorten(string text, int longest = Longest)
    {
        if (text.Length <= longest)
        {
            return text;
        }

        int slash = text.Replace('\\', '/').LastIndexOf('/');
        int name = slash >= 0 ? text.Length - slash : 0;
        if (name > 0 && name <= longest - 4)
        {
            return text[..(longest - name - 1)] + "…" + text[^name..];
        }

        int head = (longest - 1) / 2;
        return text[..head] + "…" + text[^(longest - 1 - head)..];
    }

    private static string FirstLine(string text) => text.ReplaceLineEndings("\n").Split('\n')[0].Trim();

    private static string Host(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? page)
            ? Shorten(page.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? page.Host[4..] : page.Host)
            : "a page";

    /// <summary>The plain words of a kind with nothing to aim at; a tool the desktop does not know, by its own name.</summary>
    private static string Plain(string kind, string tool) => kind switch
    {
        ToolKinds.Check => "Running the checks",
        ToolKinds.Agent => "Running an agent",
        ToolKinds.TodoAdd => "Adding a to-do",
        ToolKinds.TodoUpdate => "Updating a to-do",
        ToolKinds.TodoList => "Reading the to-do list",
        ToolKinds.Todo => "Updating the to-do list",
        ToolKinds.Notes => "Updating the task notes",
        ToolKinds.Memory => "Checking memory",
        ToolKinds.Episode => "Noting the work so far",
        ToolKinds.Plan => "Submitting the plan",
        ToolKinds.Goal => "Finishing the goal",
        ToolKinds.Summary => "Summarising the conversation",
        ToolKinds.Repo => "Reading the repository",
        ToolKinds.ConnectedSearch => "Searching the connected tools",
        ToolKinds.Connected => "Using a connected tool",
        ToolKinds.GitHub => "Asking GitHub",
        ToolKinds.Preview => "Checking the preview",
        ToolKinds.Mockup => "Drawing a mockup",
        _ => "Using " + Shorten(tool.Replace('_', ' ')),
    };
}
