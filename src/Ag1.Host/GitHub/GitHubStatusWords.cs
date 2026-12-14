using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.GitHub;

/// <summary>
/// The words of the GitHub connection for the Settings page (2026-12-03): how it was connected, what it lets AG1 Sharp do in one line,
/// where the app is installed, and after a disconnect what is left on GitHub and where to remove it.
/// </summary>
internal static class GitHubStatusWords
{
    /// <summary>How it was connected: "AG1 Sharp's GitHub app", "the GitHub CLI", "a token".</summary>
    public static string Way(string way) => way switch
    {
        GitHubWays.Device => "AG1 Sharp's GitHub app",
        GitHubWays.Cli => "the GitHub CLI",
        _ => "a token",
    };

    /// <summary>What the connection lets AG1 Sharp do, in one line.</summary>
    public static string Permissions(GitHubConnection connection, IReadOnlyList<GitHubInstallation>? installations)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.Equals(connection.Way, GitHubWays.Device, StringComparison.Ordinal) && connection.Scopes.Count == 0)
        {
            Dictionary<string, string> given = installations is { Count: > 0 }
                ? installations.SelectMany(static installation => installation.Permissions).GroupBy(static pair => pair.Key, StringComparer.Ordinal)
                    .ToDictionary(static group => group.Key, static group => group.Any(static pair => string.Equals(pair.Value, "write", StringComparison.Ordinal)) ? "write" : "read", StringComparer.Ordinal)
                : Registered;
            return App(given);
        }

        if (connection.Scopes.Count > 0)
        {
            var parts = new List<string>();
            parts.Add(connection.Scopes.Contains("repo", StringComparer.Ordinal) ? "every repository you can reach, private ones included" : connection.Scopes.Contains("public_repo", StringComparer.Ordinal) ? "your public repositories" : "no repositories");
            if (connection.Scopes.Contains("workflow", StringComparer.Ordinal))
            {
                parts.Add("workflow files");
            }

            if (connection.Scopes.Any(static scope => scope.EndsWith(":org", StringComparison.Ordinal)))
            {
                parts.Add("which organisations you belong to");
            }

            if (connection.Scopes.Contains("gist", StringComparer.Ordinal))
            {
                parts.Add("your gists");
            }

            return "Reaches " + Join(parts) + "; your settings below decide what models may do.";
        }

        return string.Equals(connection.TokenKind, "Fine-grained personal access token", StringComparison.Ordinal)
            ? "Only the repositories and permissions you chose when you made the token; your settings below decide what models may do."
            : "What the token allows; your settings below decide what models may do.";
    }

    /// <summary>One line per installation: "Your account: 4 repositories", "acme: all repositories".</summary>
    public static GitHubInstallationBody Installation(GitHubInstallation installation, string? login)
    {
        ArgumentNullException.ThrowIfNull(installation);
        string who = string.Equals(installation.Account, login, StringComparison.OrdinalIgnoreCase) ? "Your account" : installation.Account;
        string what = installation.All ? "all repositories"
            : installation.Repositories is { } chosen ? string.Create(CultureInfo.InvariantCulture, $"{chosen.Count} {(chosen.Count == 1 ? "repository" : "repositories")}")
            : "the repositories you chose";
        return new GitHubInstallationBody(installation.Id, installation.Account, installation.Organization, installation.All, who + ": " + what, installation.ChangePage, installation.Repositories?.Count);
    }

    /// <summary>What is left on GitHub after a disconnect, and the pages where it is removed.</summary>
    public static (string Next, IReadOnlyList<GitHubLinkBody> Links) Left(string? way) => way switch
    {
        GitHubWays.Device => (
            "AG1 Sharp's copy of your sign-in is deleted. On GitHub, its app stays installed and authorised until you remove it there.",
            [new("Uninstall AG1 Sharp's app from your accounts", GitHubApp.InstallationsPage), new("Revoke its authorisation to act for you", GitHubApp.AuthorizedAppsPage)]),
        GitHubWays.Cli => (
            "AG1 Sharp's copy of the GitHub CLI's sign-in is deleted. The GitHub CLI itself stays signed in; run gh auth logout to sign it out, or revoke it on GitHub.",
            [new("Revoke the GitHub CLI's access on GitHub", GitHubApp.OAuthAppsPage)]),
        GitHubWays.Token => (
            "AG1 Sharp's copy of your token is deleted. The token itself keeps working until it expires or you delete it on GitHub.",
            [new("Your tokens on GitHub", GitHubApp.TokensPage)]),
        _ => ("Nothing was connected.", []),
    };

    /// <summary>What the registered app may do, until GitHub lists an installation's own permissions.</summary>
    private static Dictionary<string, string> Registered => new(StringComparer.Ordinal)
    {
        ["actions"] = "write",
        ["contents"] = "write",
        ["issues"] = "write",
        ["pull_requests"] = "write",
        ["checks"] = "read",
        ["statuses"] = "read",
        ["metadata"] = "read",
    };

    private static string App(Dictionary<string, string> given)
    {
        string[] order = ["contents", "issues", "pull_requests", "actions", "workflows", "checks", "statuses", "administration", "secrets"];
        string[] writes = [.. order.Where(name => string.Equals(given.GetValueOrDefault(name), "write", StringComparison.Ordinal)).Select(Name)];
        string[] reads = [.. order.Where(name => string.Equals(given.GetValueOrDefault(name), "read", StringComparison.Ordinal)).Select(Name)];
        var text = new List<string>();
        if (writes.Length > 0)
        {
            text.Add("read and change " + Join(writes));
        }

        if (reads.Length > 0)
        {
            text.Add("read " + Join(reads));
        }

        string line = "In the repositories you chose: " + (text.Count == 0 ? "nothing yet" : string.Join("; ", text)) + ".";
        return string.Equals(given.GetValueOrDefault("workflows"), "write", StringComparison.Ordinal) ? line : line + " It cannot change workflow files, settings or secrets.";
    }

    private static string Name(string permission) => permission switch
    {
        "contents" => "code",
        "pull_requests" => "pull requests",
        "actions" => "workflow runs",
        "workflows" => "workflow files",
        "statuses" => "commit statuses",
        "administration" => "settings",
        _ => permission,
    };

    private static string Join(IReadOnlyList<string> parts) =>
        parts.Count <= 1 ? string.Concat(parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
}
