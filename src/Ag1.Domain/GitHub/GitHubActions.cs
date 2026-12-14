namespace Ag1.Domain.GitHub;

/// <summary>
/// Every action of the <c>github</c> tool (GitHub stage 2, 2026-12-03), each with the class of action the owner's table decides it by, and
/// the members it requires and may take besides <c>action</c>, <c>owner</c> and <c>repo</c>. The schema's list of actions, the argument
/// check and the decision point all read this one table, so an action cannot be offered without its class.
/// </summary>
public static class GitHubActions
{
    /// <summary>One action.</summary>
    /// <param name="Name">The action's name, as the model writes it.</param>
    /// <param name="Class">The class the owner's table decides it by.</param>
    /// <param name="Required">The members it needs.</param>
    /// <param name="Optional">The members it may take.</param>
    /// <param name="Git">Whether it moves commits between the folder and GitHub (push, fetch, pull, clone).</param>
    public sealed record Action(string Name, GitHubActionClass Class, IReadOnlyList<string> Required, IReadOnlyList<string> Optional, bool Git = false);

    private static readonly string[] List = ["state", "page", "per_page"];

    /// <summary>The actions, in the order the schema lists them.</summary>
    public static IReadOnlyList<Action> All { get; } =
    [
        new("repo_view", GitHubActionClass.Read, [], []),
        new("file_view", GitHubActionClass.Read, ["path"], ["ref"]),
        new("issue_list", GitHubActionClass.Read, [], List),
        new("issue_view", GitHubActionClass.Read, ["number"], []),
        new("issue_search", GitHubActionClass.Read, ["q"], ["page", "per_page"]),
        new("issue_create", GitHubActionClass.Comment, ["title"], ["body", "labels", "assignees"]),
        new("issue_edit", GitHubActionClass.Comment, ["number"], ["labels", "assignees", "state"]),
        new("issue_comment", GitHubActionClass.Comment, ["number", "body"], []),
        new("pr_list", GitHubActionClass.Read, [], List),
        new("pr_view", GitHubActionClass.Read, ["number"], []),
        new("pr_files", GitHubActionClass.Read, ["number"], ["page", "per_page"]),
        new("pr_diff", GitHubActionClass.Read, ["number"], []),
        new("pr_create", GitHubActionClass.PullRequest, ["title", "head", "base"], ["body", "draft"]),
        new("pr_update", GitHubActionClass.PullRequest, ["number"], ["title", "body"]),
        new("pr_ready", GitHubActionClass.PullRequest, ["number"], []),
        new("pr_reply", GitHubActionClass.Comment, ["number", "comment_id", "body"], []),
        new("pr_reviewers", GitHubActionClass.PullRequest, ["number", "reviewers"], []),
        new("pr_close", GitHubActionClass.Merge, ["number"], []),
        new("pr_reopen", GitHubActionClass.PullRequest, ["number"], []),
        new("pr_merge", GitHubActionClass.Merge, ["number"], ["merge_method"]),
        new("checks_view", GitHubActionClass.Read, [], ["ref", "number", "page", "per_page"]),
        new("checks_wait", GitHubActionClass.Read, [], ["ref", "number", "timeout"]),
        new("run_view", GitHubActionClass.Read, ["run_id"], []),
        new("job_log", GitHubActionClass.Read, ["job_id"], []),
        new("run_rerun", GitHubActionClass.Workflows, ["run_id"], []),
        new("push", GitHubActionClass.Push, [], ["branch", "force"], Git: true),
        new("fetch", GitHubActionClass.Read, [], ["branch"], Git: true),
        new("pull", GitHubActionClass.Read, [], ["branch"], Git: true),
        new("clone", GitHubActionClass.Read, [], [], Git: true),
    ];

    /// <summary>The action called <paramref name="name"/>; null for none.</summary>
    public static Action? Find(string? name) => All.FirstOrDefault(action => string.Equals(action.Name, name, StringComparison.Ordinal));

    /// <summary>The class of <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentException">There is no such action.</exception>
    public static GitHubActionClass ClassOf(string? name) => Find(name)?.Class ?? throw new ArgumentException($"'{name}' is not an action of github.", nameof(name));

    /// <summary>Whether <paramref name="name"/> writes to GitHub.</summary>
    public static bool Writes(string? name) => Find(name) is { } action && action.Class != GitHubActionClass.Read;
}
