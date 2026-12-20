using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A group's one line (the owner, 2026-12-04: "one concise explanatory line"): what its finished steps did, in the fewest plain words,
/// counted by kind in the order each kind first came ("Read 3 files, ran 2 commands, edited NOTES.md", "Added 11 to-dos"), then what
/// did not succeed and why ("11 to-dos were not added: wrong format"). How long it worked leads the line only when that was worth
/// saying (<see cref="WorthSaying"/>); a time alone is never the line.
/// </summary>
internal static class GroupWords
{
    /// <summary>The least time worked that the line says: below it the steps were quick, and their words are the whole line.</summary>
    public static readonly TimeSpan WorthSaying = TimeSpan.FromSeconds(5);

    /// <summary>The line of a group of <paramref name="calls"/> that worked <paramref name="workedMs"/>; empty while none has finished.</summary>
    public static string Line(IReadOnlyList<ToolCallItem> calls, long? workedMs)
    {
        string done = Done(calls);
        if (calls is [{ Tool: "shell", Outcome: "done" } command])
        {
            // Only a successful, single command may replace the count. Keep the actual command
            // in the expandable row and retain the Host's reason on every failure.
            string? action = WorkWords.Described(WorkWords.Argument(command.Arguments, "description"))
                ?? CommandWords.Activity(WorkWords.Argument(command.Arguments, "command") ?? command.Summary);
            if (action is { Length: > 0 })
            {
                done = char.ToLowerInvariant(action[0]) + action[1..];
            }
        }

        if (done.Length == 0)
        {
            return string.Empty;
        }

        return workedMs is { } ms && ms >= WorthSaying.TotalMilliseconds
            ? "Worked for " + WorkWords.Short(ms) + " · " + done
            : char.ToUpperInvariant(done[0]) + done[1..];
    }

    /// <summary>What the finished calls did and what did not succeed, in lower case; empty while none has finished.</summary>
    public static string Done(IReadOnlyList<ToolCallItem> calls)
    {
        var kinds = new List<(string Kind, List<ToolCallItem> Calls)>();
        var problems = new List<(string Kind, string Outcome, string Reason, int Count)>();
        foreach (ToolCallItem call in calls.Where(static call => !call.IsRunning))
        {
            string kind = ToolKinds.Of(call.Tool, call.Arguments);
            if (call.IsProblem)
            {
                string outcome = call.Outcome is "failed" ? "failed" : call.Outcome is "cancelled" ? "cancelled" : "notRun";
                string said = Failed(kind, outcome, 2);
                string reason = FailureWords.Reason(call.Outcome, call.Detail) is var why && said.Contains(why, StringComparison.Ordinal) ? string.Empty : FailureWords.Reason(call.Outcome, call.Detail);
                int items = string.Equals(kind, ToolKinds.TodoAdd, StringComparison.Ordinal) ? ToolKinds.Items(call.Arguments) : 1;
                int at = problems.FindIndex(entry => string.Equals(entry.Kind, kind, StringComparison.Ordinal) && string.Equals(entry.Outcome, outcome, StringComparison.Ordinal) && string.Equals(entry.Reason, reason, StringComparison.Ordinal));
                if (at < 0)
                {
                    problems.Add((kind, outcome, reason, items));
                }
                else
                {
                    problems[at] = problems[at] with { Count = problems[at].Count + items };
                }

                continue;
            }

            int index = kinds.FindIndex(entry => string.Equals(entry.Kind, kind, StringComparison.Ordinal));
            if (index < 0)
            {
                kinds.Add((kind, [call]));
            }
            else
            {
                kinds[index].Calls.Add(call);
            }
        }

        IEnumerable<string> parts = kinds.Select(static entry => Counted(entry.Kind, entry.Calls))
            .Concat(problems.Select(static problem => Failed(problem.Kind, problem.Outcome, problem.Count) + (problem.Reason.Length > 0 ? ": " + problem.Reason : string.Empty)));
        return string.Join(", ", parts.Where(static part => part.Length > 0));
    }

    /// <summary>What <paramref name="calls"/> of one kind did, in lower case.</summary>
    internal static string Counted(string kind, List<ToolCallItem> calls)
    {
        int count = calls.Count;
        string Many(string one, string many) => count == 1 ? one : string.Create(CultureInfo.CurrentCulture, $"{count} {many}");
        string Files(string verb) => Distinct(calls) == 1 ? verb + " " + Name(calls[0].Summary) : string.Create(CultureInfo.CurrentCulture, $"{verb} {Distinct(calls)} files");
        int items = string.Equals(kind, ToolKinds.TodoAdd, StringComparison.Ordinal) ? calls.Sum(static call => ToolKinds.Items(call.Arguments)) : 0;
        return kind switch
        {
            ToolKinds.Read => Files("read"),
            ToolKinds.Write => Files("wrote"),
            ToolKinds.Edit => Files("edited"),
            ToolKinds.Run => "ran " + Many("a command", "commands"),
            ToolKinds.Job => "started " + Many("a background job", "background jobs"),
            ToolKinds.Check => "ran the checks" + Times(count),
            ToolKinds.Search => "searched the files" + Times(count),
            ToolKinds.List => "listed " + Many("a folder", "folders"),
            ToolKinds.Web => "searched the web" + Times(count),
            ToolKinds.Page => "read " + Many("a page", "pages"),
            ToolKinds.Download => "downloaded " + Many("an image", "images"),
            ToolKinds.Agent => "ran " + Many("an agent", "agents"),
            ToolKinds.TodoAdd => items == 1 ? "added a to-do" : string.Create(CultureInfo.CurrentCulture, $"added {items} to-dos"),
            ToolKinds.TodoUpdate => "updated " + Many("a to-do", "to-dos"),
            ToolKinds.TodoList => "read the to-do list",
            ToolKinds.Todo => "updated the to-do list",
            ToolKinds.Notes => "updated the task notes",
            ToolKinds.Memory => "checked memory",
            ToolKinds.Episode => "noted the work so far",
            ToolKinds.Plan => "submitted a plan",
            ToolKinds.Goal => Many("reported the result", "results reported"),
            ToolKinds.Summary => "summarised the conversation",
            ToolKinds.Repo => "read the repository" + Times(count),
            ToolKinds.ConnectedSearch => "searched the connected tools",
            ToolKinds.Connected => "used " + Many("a connected tool", "connected tools"),
            ToolKinds.GitHub => "made " + Many("a GitHub request", "GitHub requests"),
            ToolKinds.Preview => "checked the preview" + Times(count),
            ToolKinds.Mockup => "showed " + Many("a mockup", "mockups"),
            _ => "used " + Many("a tool", "tools"),
        };
    }

    /// <summary>That <paramref name="count"/> steps of a kind did not succeed, as said for that kind.</summary>
    internal static string Failed(string kind, string outcome, int count)
    {
        bool one = count == 1;
        string ran = string.Equals(outcome, "failed", StringComparison.Ordinal) ? "failed" : string.Equals(outcome, "cancelled", StringComparison.Ordinal) ? (one ? "was stopped" : "were stopped") : "did not run";
        string phrase = kind switch
        {
            ToolKinds.Read => one ? "file could not be read" : "files could not be read",
            ToolKinds.Page => one ? "page could not be read" : "pages could not be read",
            ToolKinds.Download => one ? "image was not downloaded" : "images were not downloaded",
            ToolKinds.Write or ToolKinds.Edit => one ? "file was not changed" : "files were not changed",
            ToolKinds.Run or ToolKinds.Job or ToolKinds.Check => (one ? "command " : "commands ") + ran,
            ToolKinds.Search => (one ? "search " : "searches ") + ran,
            ToolKinds.Web => (one ? "web search " : "web searches ") + ran,
            ToolKinds.List => one ? "folder could not be listed" : "folders could not be listed",
            ToolKinds.Agent => one ? "agent did not finish" : "agents did not finish",
            ToolKinds.TodoAdd => one ? "to-do was not added" : "to-dos were not added",
            ToolKinds.TodoUpdate or ToolKinds.Todo or ToolKinds.TodoList => one ? "to-do was not updated" : "to-dos were not updated",
            ToolKinds.Notes => one ? "note was not kept" : "notes were not kept",
            ToolKinds.Memory => (one ? "memory request " : "memory requests ") + ran,
            ToolKinds.Episode => one ? "summary of the work so far was not kept" : "summaries of the work so far were not kept",
            ToolKinds.Plan => one ? "plan was not submitted" : "plans were not submitted",
            ToolKinds.Goal => one ? "result was not reported" : "results were not reported",
            ToolKinds.Summary => one ? "summary of the conversation was not submitted" : "summaries of the conversation were not submitted",
            ToolKinds.Repo => (one ? "repository request " : "repository requests ") + ran,
            ToolKinds.ConnectedSearch => (one ? "search of the connected tools " : "searches of the connected tools ") + ran,
            ToolKinds.Connected => (one ? "connected tool request " : "connected tool requests ") + ran,
            ToolKinds.GitHub => (one ? "GitHub request " : "GitHub requests ") + ran,
            ToolKinds.Preview => (one ? "preview check " : "preview checks ") + ran,
            ToolKinds.Mockup => one ? "mockup was not shown" : "mockups were not shown",
            _ => one ? "step did not finish" : "steps did not finish",
        };
        return one
            ? ("aeiou".Contains(phrase[0], StringComparison.Ordinal) ? "an " : "a ") + phrase
            : string.Create(CultureInfo.CurrentCulture, $"{count} {phrase}");
    }

    private static string Times(int count) => count == 1 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $" {count} times");

    private static int Distinct(List<ToolCallItem> calls) => Math.Max(1, calls.Select(static call => call.Summary).Distinct(StringComparer.Ordinal).Count());

    /// <summary>A path's file name, as a line says it.</summary>
    internal static string Name(string path)
    {
        string trimmed = path.Replace('\\', '/').TrimEnd('/');
        int slash = trimmed.LastIndexOf('/');
        return slash >= 0 && slash < trimmed.Length - 1 ? trimmed[(slash + 1)..] : trimmed.Length > 0 ? trimmed : "a file";
    }
}
