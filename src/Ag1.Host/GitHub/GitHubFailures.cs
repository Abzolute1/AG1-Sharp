using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.GitHub;

/// <summary>
/// What a refusal from GitHub means and what to do next, in plain words (research 4.10, the GitHub brief of 2026-12-03): signed out or
/// revoked, an organisation's single sign-on (with the link GitHub sends), a repository the app was not given or an account it is not
/// installed on, an organisation that must approve the app, a change GitHub refuses to workflow files, a token without the permission,
/// and the two rate limits. Null when GitHub's own message says it best.
/// </summary>
internal static class GitHubFailures
{
    /// <summary>What the owner reads when the sign-in cannot be renewed.</summary>
    public const string SignedOut = "GitHub signed AG1 Sharp out, so nothing was sent. Connect GitHub again in Settings, GitHub.";

    /// <summary>What the owner reads when the six-month sign-in ended.</summary>
    public const string Ended = "Your GitHub sign-in has ended (it lasts six months, less if it was revoked on GitHub), so nothing was sent. Connect GitHub again in Settings, GitHub.";

    /// <summary>What the owner reads when GitHub no longer accepts a pasted token.</summary>
    public const string TokenRefused = "GitHub no longer accepts the token you pasted, so nothing was sent. Make a new one on GitHub and paste it in Settings, GitHub.";

    /// <summary>The sentence for a refusal; null when there is nothing to add to GitHub's message.</summary>
    /// <param name="status">GitHub's status.</param>
    /// <param name="header">Reads one of GitHub's headers.</param>
    /// <param name="message">GitHub's own message, or null.</param>
    /// <param name="way">How GitHub is connected (<see cref="GitHubWays"/>), or null.</param>
    /// <param name="repository">The repository asked about, <c>owner/name</c>, or null.</param>
    /// <param name="installations">Where AG1 Sharp's app is installed, when known.</param>
    /// <param name="slug">The app's name on github.com, for its install page; null when not known.</param>
    public static string? Explain(int status, Func<string, string?> header, string? message, string? way, string? repository, IReadOnlyList<GitHubInstallation>? installations, string? slug)
    {
        ArgumentNullException.ThrowIfNull(header);
        string said = message ?? string.Empty;
        string? owner = repository?.Split('/')[0];
        if (status == 401)
        {
            return string.Equals(way, GitHubWays.Token, StringComparison.Ordinal) ? TokenRefused : SignedOut;
        }

        if (status == 403 && header("X-GitHub-SSO") is { } sso && sso.Contains("required", StringComparison.OrdinalIgnoreCase))
        {
            string? page = SsoPage(sso);
            string organisation = OrganisationOf(page) ?? owner ?? "this organisation";
            return $"The organisation {organisation} uses single sign-on, and you need to authorise AG1 Sharp for it. "
                + (page is null ? $"Open GitHub, sign in to {organisation}, then try again." : $"Open {page}, then try again.");
        }

        bool app = string.Equals(way, GitHubWays.Device, StringComparison.Ordinal);
        if (said.Contains("workflow", StringComparison.OrdinalIgnoreCase) && status is 403 or 422 or 404)
        {
            return "GitHub refuses changes to workflow files (.github/workflows) from AG1 Sharp, which was not given that permission. Make that change yourself.";
        }

        if (status == 403 && said.Contains("OAuth App access restrictions", StringComparison.OrdinalIgnoreCase))
        {
            string organisation = OrganisationIn(said) ?? owner ?? "this organisation";
            return $"The organisation {organisation} must approve this app before it can reach its repositories. Ask an owner of {organisation} to approve it on GitHub.";
        }

        if (app && repository is not null && owner is not null && status is 403 or 404 && installations is { } known)
        {
            if (known.FirstOrDefault(installation => string.Equals(installation.Account, owner, StringComparison.OrdinalIgnoreCase)) is not { } installation)
            {
                return $"AG1 Sharp's GitHub app is not installed on {owner}, so it cannot reach {repository}. Install it there: {GitHubApp.InstallPage(slug)}"
                    + " (in an organisation, an owner may have to approve it).";
            }

            if (installation.Covers(repository) == false)
            {
                return $"AG1 Sharp's GitHub app was not given {repository}. Add it on GitHub: {installation.ChangePage}";
            }
        }

        if (status == 403 && said.Contains("not accessible by integration", StringComparison.OrdinalIgnoreCase))
        {
            return $"AG1 Sharp's GitHub app may not do this{In(repository)}: it can read and write code, issues, pull requests and workflow runs, and read checks and commit statuses, nothing more.";
        }

        if (status == 403 && said.Contains("personal access token", StringComparison.OrdinalIgnoreCase))
        {
            return $"The token you pasted does not allow this{In(repository)}. Give it that permission on GitHub ({GitHubApp.TokensPage}), or connect with AG1 Sharp's GitHub app.";
        }

        return null;
    }

    /// <summary>What a request held back by GitHub's hourly limit reads.</summary>
    public static string HourlyLimit(DateTimeOffset resumes) =>
        string.Create(CultureInfo.InvariantCulture, $"GitHub's hourly limit for your account is used up, so nothing was sent. It resumes at {resumes:HH:mm} UTC; wait until then.");

    /// <summary>What a request held back after GitHub asked to slow down reads.</summary>
    public static string SlowDown(DateTimeOffset resumes) =>
        string.Create(CultureInfo.InvariantCulture, $"GitHub asked AG1 Sharp to slow down, so nothing was sent. It sends again from {resumes:HH:mm:ss} UTC; make fewer requests, and wait before writing again.");

    /// <summary>The page in GitHub's <c>X-GitHub-SSO</c> header: <c>required; url=https://github.com/orgs/acme/sso?...</c>.</summary>
    private static string? SsoPage(string header)
    {
        int at = header.IndexOf("url=", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return null;
        }

        string page = header[(at + 4)..].Split(';', 2)[0].Trim();
        return Uri.TryCreate(page, UriKind.Absolute, out Uri? address) && string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
            && string.Equals(address.Host, "github.com", StringComparison.OrdinalIgnoreCase) ? address.AbsoluteUri : null;
    }

    private static string? OrganisationOf(string? page)
    {
        if (page is null)
        {
            return null;
        }

        string[] parts = new Uri(page).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts is ["orgs", { } organisation, ..] && Domain.GitHub.GitHubAccessPolicy.IsName(organisation) ? organisation : null;
    }

    /// <summary>The organisation GitHub's message names in backticks, such as "the `acme` organization".</summary>
    private static string? OrganisationIn(string message)
    {
        int open = message.IndexOf('`', StringComparison.Ordinal);
        int close = open < 0 ? -1 : message.IndexOf('`', open + 1);
        return close > open + 1 && Domain.GitHub.GitHubAccessPolicy.IsName(message[(open + 1)..close]) ? message[(open + 1)..close] : null;
    }

    private static string In(string? repository) => repository is null ? string.Empty : " in " + repository;
}
