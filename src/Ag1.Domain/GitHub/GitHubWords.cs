namespace Ag1.Domain.GitHub;

/// <summary>
/// The sentences of the GitHub decision and of the Settings page (2026-12-03), in plain words: what a class is called, why something is
/// refused and where to change it, why the owner is asked, and what a grant means for one model on one repository.
/// </summary>
public static class GitHubWords
{
    /// <summary>Where the owner changes what models may do on GitHub.</summary>
    public const string Where = "Settings, GitHub";

    /// <summary>The name of a class, as the Settings page shows it.</summary>
    public static string Label(GitHubActionClass actionClass) => actionClass switch
    {
        GitHubActionClass.Read => "Read",
        GitHubActionClass.Comment => "Comment and open issues",
        GitHubActionClass.PullRequest => "Open and update pull requests",
        GitHubActionClass.Push => "Push to its own branches",
        GitHubActionClass.Merge => "Merge and close pull requests",
        GitHubActionClass.Workflows => "Re-run and start workflows",
        GitHubActionClass.PushDefault => "Push straight to the default branch",
        _ => "Force push (with lease, never to the default branch)",
    };

    /// <summary>What a class does, after "may": "comment and open issues".</summary>
    public static string Verb(GitHubActionClass actionClass) => actionClass switch
    {
        GitHubActionClass.Read => "read",
        GitHubActionClass.Comment => "comment and open issues",
        GitHubActionClass.PullRequest => "open and update pull requests",
        GitHubActionClass.Push => "push to its own branches",
        GitHubActionClass.Merge => "merge and close pull requests",
        GitHubActionClass.Workflows => "re-run and start workflows",
        GitHubActionClass.PushDefault => "push straight to the default branch",
        _ => "force push",
    };

    /// <summary>The short form a summary lists: "open pull requests".</summary>
    public static string Brief(GitHubActionClass actionClass) => actionClass switch
    {
        GitHubActionClass.Comment => "comment",
        GitHubActionClass.PullRequest => "open pull requests",
        GitHubActionClass.Push => "push to its own branches",
        GitHubActionClass.Merge => "merge",
        GitHubActionClass.Workflows => "re-run workflows",
        GitHubActionClass.PushDefault => "push to the default branch",
        GitHubActionClass.ForcePush => "force push",
        _ => "read",
    };

    /// <summary>The setting in words: "Allowed", "Ask first", "Off".</summary>
    public static string Setting(GitHubClassSetting setting) => setting switch
    {
        GitHubClassSetting.Allowed => "Allowed",
        GitHubClassSetting.Ask => "Ask first",
        _ => "Off",
    };

    /// <summary>The level in words: "Blocked", "Read only", "Read and write".</summary>
    public static string Level(GitHubAccess access) => access switch
    {
        GitHubAccess.None => "Blocked",
        GitHubAccess.Read => "Read only",
        _ => "Read and write",
    };

    /// <summary>Why a model may not do what it asked, for the model and the user: the settings decided, not to work around it, where to change it.</summary>
    public static string Refused(string repository, GitHubAccess access, GitHubActionClass actionClass) => access switch
    {
        GitHubAccess.None => $"The user's GitHub settings do not let this model use {repository}; nothing was sent. Do not try to reach it another way; tell the user if it is needed. The user can change this in {Where}.",
        GitHubAccess.Read when actionClass != GitHubActionClass.Read => $"The user's GitHub settings let this model read {repository} but not write to it; nothing was sent. Do not try to write to it another way; tell the user what you would have written. The user can change this in {Where}.",
        _ => $"The user's GitHub settings do not let this model {Verb(actionClass)} in {repository}; nothing was sent. Do not try to do it another way; tell the user what you would have done. The user can turn it on in {Where}, under {repository}.",
    };

    /// <summary>Why a forced push to the default branch never runs.</summary>
    public static string ForcedToDefault(string repository, string branch) =>
        $"Force pushing to {branch}, the default branch of {repository}, is never allowed; nothing was sent. Push to another branch and open a pull request instead.";

    /// <summary>Why nothing on GitHub runs in an access level that reaches no network.</summary>
    public static string ModeRefused(string repository) =>
        $"This chat's access level does not let models use GitHub; nothing was sent to {repository}. The user can change the access level of the chat.";

    /// <summary>What the approval shows when Locked down asks.</summary>
    public static string LockedDown(string repository, string what) => $"Locked down asks before every GitHub request: {what} in {repository}.";

    /// <summary>What the approval shows when the owner's table asks first.</summary>
    public static string AskFirst(GitHubModel? model, string repository, GitHubActionClass actionClass) =>
        $"Your GitHub settings ask before {Who(model)} may {Verb(actionClass)} in {repository}.";

    /// <summary>What the approval shows when the guard after untrusted content asks.</summary>
    public static string Watched(string repository, GitHubFolder folder, bool? targetPrivate)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string why = folder.Contains(repository)
            ? $"{repository} is {(targetPrivate == false ? "public" : "not known to be private")} while this folder's repository {folder.Own} {(folder.OwnPrivate == true ? "is private" : "may be private")}"
            : folder.Own is null ? $"this chat's folder is not a repository on GitHub, so {repository} is not its own" : $"{repository} is not this folder's repository ({folder.Own})";
        return $"This chat has read content from outside, and this writes to GitHub: {why}.";
    }

    /// <summary>What a run is, for the chat: "Qwen commented on issue #12 in acme/site".</summary>
    public static string Running(GitHubModel? model, string repository, string what) => $"{Capital(Who(model))} may {what} in {repository}.";

    /// <summary>The model's name, or "this model".</summary>
    public static string Who(GitHubModel? model) => model is { Name.Length: > 0 } named ? named.Name : "this model";

    /// <summary>
    /// What a grant means for <paramref name="who"/> (one model, or a singular phrase such as "Every model") on <paramref name="repository"/>,
    /// in one or three sentences: "Qwen may read acme/site, comment and open pull requests. It asks first to merge. It may not push to the
    /// default branch or force push."
    /// </summary>
    public static string Summary(string who, string repository, GitHubGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (grant.Access == GitHubAccess.None)
        {
            return $"{who} may not use {repository}.";
        }

        if (grant.Access == GitHubAccess.Read)
        {
            return $"{who} may read {repository}, but not write to it.";
        }

        List<string> allowed = Listed(grant, GitHubClassSetting.Allowed);
        List<string> asked = Listed(grant, GitHubClassSetting.Ask);
        List<string> off = Listed(grant, GitHubClassSetting.Off);
        if (allowed.Count == 0 && asked.Count == 0)
        {
            return $"{who} may read {repository}, but not write to it.";
        }

        string text = $"{who} may read {repository}" + (allowed.Count == 0 ? "." : (allowed.Count == 1 ? " and " : ", ") + Join(allowed, "and") + ".");
        if (asked.Count > 0)
        {
            text += " It asks first to " + Join(asked, "or") + ".";
        }

        if (off.Count > 0)
        {
            text += " It may not " + Join(off, "or") + ".";
        }

        return text;
    }

    private static List<string> Listed(GitHubGrant grant, GitHubClassSetting setting) =>
        [.. GitHubClasses.Writes.Where(actionClass => grant.Classes.Of(actionClass) == setting).Select(Brief)];

    private static string Join(List<string> parts, string last) =>
        parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " " + last + " " + parts[^1];

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
