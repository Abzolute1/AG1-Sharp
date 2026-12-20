namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// How a tool call is said (plan revision 74, C17): a verb in the present while it runs ("Writing") and in the past once
/// it ran ("Wrote"), followed by what it acted on. A tool without a phrase of its own is said by its name.
/// </summary>
public static class ToolPhrases
{
    private static readonly Dictionary<string, (string Running, string Done)> Verbs = new(StringComparer.Ordinal)
    {
        ["read"] = ("Reading", "Read"),
        ["write"] = ("Writing", "Wrote"),
        ["edit"] = ("Editing", "Edited"),
        ["ls"] = ("Listing", "Listed"),
        ["grep"] = ("Searching for", "Searched for"),
        ["find"] = ("Finding", "Found"),
        ["shell"] = ("Running", "Ran"),
        ["job"] = ("Starting a job:", "Started a job:"),
        ["check"] = ("Checking", "Checked"),
        ["repo"] = ("Reading the repository:", "Read the repository:"),
        ["restore"] = ("Restoring", "Restored"),
        ["source_context"] = ("Reading an excerpt of", "Read an excerpt of"),
        ["artifact"] = ("Reading a stored result:", "Read a stored result:"),
        ["memory"] = ("Using memory:", "Used memory:"),
        ["todo"] = ("Updating the to-do list", "Updated the to-do list"),
        ["task_state"] = ("Updating the task notes", "Updated the task notes"),
        ["episode"] = ("Recording an episode", "Recorded an episode"),
        ["task"] = ("Delegating", "Delegated"),
        ["submit_plan"] = ("Submitting a plan", "Submitted a plan"),
        ["submit_summary"] = ("Summarising", "Summarised"),
        ["complete"] = ("Reporting the result", "Reported the result"),
        ["detect"] = ("Detecting the project's checks", "Detected the project's checks"),
        ["digest"] = ("Hashing", "Hashed"),
        ["identity"] = ("Checking the identity of", "Checked the identity of"),
        ["web_search"] = ("Searching the web for", "Searched the web for"),
        ["web_fetch"] = ("Reading", "Read"),
        ["web_download"] = ("Downloading", "Downloaded"),
        ["mcp_search"] = ("Searching the connected tools for", "Searched the connected tools for"),
        ["mcp_call"] = ("Using a connected tool:", "Used a connected tool:"),
        ["github"] = ("Asking GitHub:", "Asked GitHub:"),
    };

    /// <summary>What a running call is doing, for example <c>Writing notes.md…</c>.</summary>
    public static string Running(string tool, string summary) =>
        Join(Verbs.TryGetValue(tool, out (string Running, string Done) verb) ? verb.Running : "Using " + tool, Shown(tool, summary)) + "…";

    /// <summary>What a call did, for example <c>Wrote notes.md</c>.</summary>
    public static string Done(string tool, string summary) =>
        Join(Verbs.TryGetValue(tool, out (string Running, string Done) verb) ? verb.Done : "Used " + tool, Shown(tool, summary));

    /// <summary>What a call acted on, as said: for a page read, its host and path without the scheme (C21).</summary>
    private static string Shown(string tool, string summary) => summary.Length == 0 && string.Equals(tool, "ls", StringComparison.Ordinal) ? "the workspace" : WebShown(tool, summary);

    private static string WebShown(string tool, string summary) =>
        string.Equals(tool, "web_fetch", StringComparison.Ordinal) && Uri.TryCreate(summary, UriKind.Absolute, out Uri? page)
            ? (page.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? page.Host[4..] : page.Host) + (page.AbsolutePath.Length > 1 ? page.AbsolutePath.TrimEnd('/') : string.Empty)
            : summary;

    private static string Join(string verb, string summary) => summary.Length == 0 ? verb.TrimEnd(':') : verb + " " + summary;
}
