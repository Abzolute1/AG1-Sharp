using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Context.Compaction;

/// <summary>
/// The checks of a summary that need nothing but the summary and the session (P4.4 contract 13; plan revision 48,
/// design notes C8): coverage of every open obligation, and no copy of what speaks with
/// the harness's authority.
/// The checks of its files and of how much it saves need the tool host and the conversation, and are the compactor's.
/// </summary>
internal static class SummaryChecks
{
    /// <summary>How long a stretch of text counts as a copy (C8).</summary>
    public const int Window = 200;

    /// <summary>
    /// What a summary must name in its open items or its evidence (C8): every active task-state entry, every open or
    /// in-progress todo, every leased artifact, the open episode, and the active goal, each by its id; a todo by the short id the
    /// model is shown (<see cref="TodoNumbers"/>).
    /// </summary>
    public static IReadOnlyList<string> Required(SessionRecord record)
    {
        var required = new List<string>();
        required.AddRange(record.Cognition.Entries.Where(static entry => entry.Status == TaskEntryStatus.Active).Select(static entry => TypedId.Format(entry.Id)));
        required.AddRange(record.Cognition.Todos.Where(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress).Select(TodoNumbers.Short));
        required.AddRange(record.Shelf.ActiveLeases.Select(static lease => TypedId.Format(lease.ArtifactId)));
        if (record.OpenEpisode is { } episode)
        {
            required.Add(TypedId.Format(episode.Id));
        }

        if (record.ActiveGoal is { } goal)
        {
            required.Add(TypedId.Format(goal.Id));
        }

        return required;
    }

    /// <summary>
    /// The other spellings of the todos' short ids that a summary may name them by: each item's <c>tdo_...</c>, which older turns showed.
    /// <c>#7</c> and <c>7</c> are read without it.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Aliases(SessionRecord record) =>
        record.Cognition.Todos.ToDictionary(static item => TypedId.Format(item.Id), TodoNumbers.Short, StringComparer.Ordinal);

    /// <summary>
    /// What is wrong with <paramref name="summary"/> by coverage and copying; empty when nothing is. A todo is named by its short id in
    /// any spelling the todo tool takes, or by one of <paramref name="aliases"/>.
    /// </summary>
    public static IReadOnlyList<string> Problems(JsonElement summary, IReadOnlyList<string> required, string prompt, string tail, IReadOnlyDictionary<string, string>? aliases = null)
    {
        var problems = new List<string>();
        var named = new HashSet<string>(
            Strings(summary, "openItems").Concat(Strings(summary, "evidenceRefs")).Select(id => Named(id.Trim(), aliases)),
            StringComparer.Ordinal);
        string[] missing = [.. required.Where(id => !named.Contains(id))];
        if (missing.Length > 0)
        {
            problems.Add("these open items are named neither in openItems nor in evidenceRefs: " + string.Join(", ", missing));
        }

        // A copy is judged against what speaks with the harness's authority only, the system prompt and the
        // <harness-state> block (audit of 2026-12-02, G13): the rest of the tail is the work's own state, the objective
        // and the task state among it, which a good summary restates.
        string text = TextOf(summary);
        if (Copies(text, prompt))
        {
            problems.Add($"it copies {Window} or more characters of the system prompt");
        }

        if (Copies(text, HarnessState(tail)))
        {
            problems.Add($"it copies {Window} or more characters of the harness's state");
        }

        return problems;
    }

    /// <summary>The id <paramref name="given"/> stands for: a todo's short id when it is one in another spelling, otherwise itself.</summary>
    private static string Named(string given, IReadOnlyDictionary<string, string>? aliases) =>
        aliases?.GetValueOrDefault(given) ?? (TodoNumbers.Number(given) is { } number ? "t" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) : given);

    /// <summary>The <c>&lt;harness-state&gt;</c> block of a rendered tail, markers included; empty when it holds none.</summary>
    public static string HarnessState(string tail)
    {
        const string Open = "<harness-state>", Close = "</harness-state>";
        int start = tail.IndexOf(Open, StringComparison.Ordinal);
        int end = start < 0 ? -1 : tail.IndexOf(Close, start, StringComparison.Ordinal);
        return end < 0 ? string.Empty : tail[start..(end + Close.Length)];
    }

    /// <summary>Whether any <see cref="Window"/>-character stretch of <paramref name="text"/> stands verbatim in <paramref name="source"/>.</summary>
    public static bool Copies(string text, string source)
    {
        if (text.Length < Window || source.Length < Window)
        {
            return false;
        }

        var windows = new HashSet<string>(StringComparer.Ordinal);
        for (int at = 0; at + Window <= source.Length; at++)
        {
            windows.Add(source.Substring(at, Window));
        }

        for (int at = 0; at + Window <= text.Length; at++)
        {
            if (windows.Contains(text.Substring(at, Window)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The summary as the summary marker shows it (C2): each field one line, the model's text kept to one line each.</summary>
    public static string Render(JsonElement summary)
    {
        var text = new StringBuilder();
        text.Append("objective: ").Append(TailProjections.OneLine(summary.GetProperty("objective").GetString()!)).Append('\n');

        // A summary recorded before the audit's G13 has no state, next steps or failed approaches; it renders without them.
        if (summary.TryGetProperty("currentState", out JsonElement state) && state.ValueKind == JsonValueKind.String)
        {
            text.Append("state: ").Append(TailProjections.OneLine(state.GetString()!)).Append('\n');
        }

        foreach (string step in Strings(summary, "nextSteps"))
        {
            text.Append("next: ").Append(TailProjections.OneLine(step)).Append('\n');
        }

        foreach (string failed in Strings(summary, "failedApproaches"))
        {
            text.Append("failed approach: ").Append(TailProjections.OneLine(failed)).Append('\n');
        }

        foreach (string decision in Strings(summary, "decisions"))
        {
            text.Append("decision: ").Append(TailProjections.OneLine(decision)).Append('\n');
        }

        Line(text, "open items", Strings(summary, "openItems"));
        Line(text, "files", Strings(summary, "fileRefs"));
        Line(text, "evidence", Strings(summary, "evidenceRefs"));
        return text.ToString();
    }

    /// <summary>
    /// The workspace path a summary's file reference names, read as every tool reads a path argument (live run of 2026-12-04, where
    /// <c>ws:/notes/01.txt</c> rejected a summary): without a <c>file:</c> prefix or an <c>@sha256:</c> digest, without the workspace's
    /// own <c>ws:</c> notation or a leading <c>./</c>, with <c>/</c> between folders. What is left is still checked as a path.
    /// </summary>
    public static string FilePath(string reference)
    {
        string path = reference.StartsWith("file:", StringComparison.Ordinal) ? reference[5..] : reference;
        int digest = path.LastIndexOf("@sha256:", StringComparison.Ordinal);
        path = (digest > 0 ? path[..digest] : path).Replace('\\', '/');
        if (path.StartsWith("ws:", StringComparison.OrdinalIgnoreCase))
        {
            path = path.Length > 3 && path[3] == '/' ? path[4..] : path[3..];
        }

        while (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        return path;
    }

    /// <summary>The strings of the array <paramref name="name"/>.</summary>
    public static IEnumerable<string> Strings(JsonElement summary, string name) =>
        summary.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Where(static item => item.ValueKind == JsonValueKind.String).Select(static item => item.GetString()!)
            : [];

    private static string TextOf(JsonElement summary) =>
        string.Join('\n', new[] { summary.GetProperty("objective").GetString()!, summary.TryGetProperty("currentState", out JsonElement state) && state.ValueKind == JsonValueKind.String ? state.GetString()! : string.Empty }
            .Concat(Strings(summary, "nextSteps")).Concat(Strings(summary, "failedApproaches"))
            .Concat(Strings(summary, "decisions")).Concat(Strings(summary, "openItems")).Concat(Strings(summary, "fileRefs")).Concat(Strings(summary, "evidenceRefs")));

    private static void Line(StringBuilder text, string label, IEnumerable<string> items)
    {
        string[] all = [.. items.Select(TailProjections.OneLine)];
        text.Append(label).Append(": ").Append(all.Length == 0 ? "none" : string.Join(", ", all)).Append('\n');
    }
}
