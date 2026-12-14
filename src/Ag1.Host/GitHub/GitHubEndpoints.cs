using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;

namespace Ag1.Host.GitHub;

/// <summary>
/// Every endpoint of <c>api.github.com</c> the Host ever calls, with the classes of action each may serve (decision 3 of the GitHub brief
/// of 2026-12-03). A request to any other is refused before anything is sent, whatever the token could do: no deleting branches or tags,
/// no creating repositories or gists, nothing about settings, secrets, keys, webhooks, collaborators or visibility. A template's
/// <c>{x}</c> is one path segment, <c>{path+}</c> one or more.
/// </summary>
internal static class GitHubEndpoints
{
    /// <summary>One endpoint.</summary>
    /// <param name="Method">The HTTP method.</param>
    /// <param name="Template">The path, with <c>{x}</c> for one segment and <c>{path+}</c> for the rest.</param>
    /// <param name="Classes">The classes of action it may serve.</param>
    internal sealed record Endpoint(string Method, string Template, IReadOnlyList<GitHubActionClass> Classes);

    private static readonly GitHubActionClass[] Read = [GitHubActionClass.Read];

    /// <summary>The list.</summary>
    public static IReadOnlyList<Endpoint> All { get; } =
    [
        // The owner's own account, read by the Host for the Settings page.
        new("GET", "/user", Read),
        new("GET", "/user/repos", Read),
        new("GET", "/user/orgs", Read),
        new("GET", "/user/installations", Read),
        new("GET", "/user/installations/{id}/repositories", Read),

        // Reads a model may cause.
        new("GET", "/repos/{owner}/{repo}", Read),
        new("GET", "/repos/{owner}/{repo}/issues", Read),
        new("GET", "/repos/{owner}/{repo}/issues/{number}", Read),
        new("GET", "/repos/{owner}/{repo}/issues/{number}/comments", Read),
        new("GET", "/repos/{owner}/{repo}/pulls", Read),
        new("GET", "/repos/{owner}/{repo}/pulls/{number}", Read),
        new("GET", "/repos/{owner}/{repo}/pulls/{number}/files", Read),
        new("GET", "/repos/{owner}/{repo}/pulls/{number}/reviews", Read),
        new("GET", "/repos/{owner}/{repo}/pulls/{number}/comments", Read),
        new("GET", "/repos/{owner}/{repo}/commits/{ref}/check-runs", Read),
        new("GET", "/repos/{owner}/{repo}/commits/{ref}/status", Read),
        new("GET", "/repos/{owner}/{repo}/actions/runs", Read),
        new("GET", "/repos/{owner}/{repo}/actions/runs/{id}", Read),
        new("GET", "/repos/{owner}/{repo}/actions/runs/{id}/jobs", Read),
        new("GET", "/repos/{owner}/{repo}/actions/jobs/{id}/logs", Read),
        new("GET", "/repos/{owner}/{repo}/contents/{path+}", Read),

        // Stage 2's reads: a search held to one repository, and the comparison that proves a push only adds commits.
        new("GET", "/search/issues", Read),
        new("GET", "/repos/{owner}/{repo}/compare/{basehead}", Read),

        // Writes, each under its class.
        new("POST", "/repos/{owner}/{repo}/issues", [GitHubActionClass.Comment]),
        new("POST", "/repos/{owner}/{repo}/issues/{number}/comments", [GitHubActionClass.Comment]),
        new("POST", "/repos/{owner}/{repo}/pulls/{number}/comments/{id}/replies", [GitHubActionClass.Comment]),
        new("PATCH", "/repos/{owner}/{repo}/issues/{number}", [GitHubActionClass.Comment]),
        new("POST", "/repos/{owner}/{repo}/pulls", [GitHubActionClass.PullRequest]),
        new("POST", "/repos/{owner}/{repo}/pulls/{number}/requested_reviewers", [GitHubActionClass.PullRequest]),

        // The one GraphQL request, marking a pull request ready for review; its body is held to GitHubRequest.ReadyMutation (GitHubApi).
        new("POST", "/graphql", [GitHubActionClass.PullRequest]),
        new("PATCH", "/repos/{owner}/{repo}/pulls/{number}", [GitHubActionClass.PullRequest, GitHubActionClass.Merge]),
        new("PUT", "/repos/{owner}/{repo}/pulls/{number}/merge", [GitHubActionClass.Merge]),
        new("POST", "/repos/{owner}/{repo}/actions/runs/{id}/rerun", [GitHubActionClass.Workflows]),
        new("POST", "/repos/{owner}/{repo}/actions/runs/{id}/rerun-failed-jobs", [GitHubActionClass.Workflows]),
        new("POST", "/repos/{owner}/{repo}/actions/workflows/{id}/dispatches", [GitHubActionClass.Workflows]),
    ];

    /// <summary>The endpoint <paramref name="method"/> and <paramref name="pathAndQuery"/> reach; null when the list has none.</summary>
    public static Endpoint? Find(string method, string pathAndQuery)
    {
        ArgumentNullException.ThrowIfNull(pathAndQuery);
        string[] path = pathAndQuery.Split('?', 2)[0].Split('/');
        if (path.Length < 2 || path[0].Length != 0 || path.Skip(1).Any(static segment => segment.Length == 0 || Uri.UnescapeDataString(segment) is "." or ".."))
        {
            return null;
        }

        return All.FirstOrDefault(endpoint => string.Equals(endpoint.Method, method, StringComparison.Ordinal) && Matches(endpoint.Template.Split('/'), path));
    }

    /// <summary>Refuses, before anything is sent, a request whose endpoint is not on the list or does not serve <paramref name="actionClass"/>.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-GH-008</c>.</exception>
    public static void Check(string method, string pathAndQuery, GitHubActionClass actionClass)
    {
        if (Find(method, pathAndQuery) is not { } endpoint || !endpoint.Classes.Contains(actionClass))
        {
            throw new Ag1Exception(ErrorCodes.GitHubEndpointRefused, $"AG1 Sharp never makes this request to GitHub ({method} {pathAndQuery.Split('?', 2)[0]}); nothing was sent.");
        }
    }

    private static bool Matches(string[] template, string[] path)
    {
        for (int index = 0; index < template.Length; index++)
        {
            string part = template[index];
            if (string.Equals(part, "{path+}", StringComparison.Ordinal))
            {
                return path.Length > index;
            }

            if (index >= path.Length)
            {
                return false;
            }

            bool any = part.StartsWith('{') && part.EndsWith('}');
            if (!any && !string.Equals(part, path[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return template.Length == path.Length;
    }
}
