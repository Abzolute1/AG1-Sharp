using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.Kernel.GitHub;

/// <summary>What the model reads after a write of the <c>github</c> tool succeeded (GitHub stage 2): one short line, with the page's address.</summary>
internal static class GitHubAnswers
{
    /// <summary>The answer to a write whose success has no body to read; null for any other action.</summary>
    public static string? Fixed(string action) => action switch
    {
        "run_rerun" => "The failed jobs of the run are starting again. Wait for them with checks_wait, or read them with run_view.\n",
        _ => null,
    };

    /// <summary>Appends the answer to <paramref name="action"/>.</summary>
    /// <exception cref="InvalidOperationException">The action is not one of the tool's.</exception>
    public static void Of(StringBuilder text, string action, JsonElement root)
    {
        ArgumentNullException.ThrowIfNull(text);
        string number = GitHubText.Num(root, "number");
        string page = GitHubText.Str(root, "html_url");
        switch (action)
        {
            case "issue_comment":
                text.Append("Commented: ").Append(page).Append('\n');
                break;
            case "pr_reply":
                text.Append("Replied: ").Append(page).Append('\n');
                break;
            case "issue_create":
                text.Append(CultureInfo.InvariantCulture, $"Opened issue #{number}: ").Append(page).Append('\n');
                break;
            case "issue_edit":
                text.Append(CultureInfo.InvariantCulture, $"Issue #{number} is {GitHubText.Str(root, "state")}");
                Names(text, root, "labels", "name", "labels");
                Names(text, root, "assignees", "login", "assigned to");
                text.Append(": ").Append(page).Append('\n');
                break;
            case "pr_create":
                text.Append(CultureInfo.InvariantCulture, $"Opened pull request #{number}");
                text.Append(GitHubText.Bool(root, "draft") ? " as a draft; mark it ready with pr_ready when it is" : string.Empty).Append(": ").Append(page).Append('\n');
                text.Append("Pushing more commits to its branch updates it; do not open another.\n");
                break;
            case "pr_update":
                text.Append(CultureInfo.InvariantCulture, $"Updated pull request #{number}: ").Append(page).Append('\n');
                break;
            case "pr_close" or "pr_reopen":
                text.Append(CultureInfo.InvariantCulture, $"Pull request #{number} is {GitHubText.Str(root, "state")}: ").Append(page).Append('\n');
                break;
            case "pr_reviewers":
                text.Append(CultureInfo.InvariantCulture, $"Asked for reviews of #{number}");
                Names(text, root, "requested_reviewers", "login", "from");
                text.Append(": ").Append(page).Append('\n');
                break;
            case "pr_merge":
                text.Append(GitHubText.Bool(root, "merged") ? "Merged" : "Not merged").Append(": ").Append(GitHubText.OneLine(GitHubText.Str(root, "message")));
                text.Append(GitHubText.Str(root, "sha") is { Length: >= 7 } sha ? " (" + sha[..7] + ")" : string.Empty).Append('\n');
                break;
            case "pr_ready":
                text.Append("The pull request is ready for review.\n");
                break;
            default:
                throw new InvalidOperationException($"'{action}' is not an action of github.");
        }
    }

    private static void Names(StringBuilder text, JsonElement root, string member, string name, string what)
    {
        if (root.TryGetProperty(member, out JsonElement items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0)
        {
            text.Append("; ").Append(what).Append(' ').Append(string.Join(", ", items.EnumerateArray().Select(item => GitHubText.OneLine(GitHubText.Str(item, name)))));
        }
    }
}
