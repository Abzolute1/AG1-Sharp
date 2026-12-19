using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.GitHub;

/// <summary>
/// The owner's own GitHub account as the Host reads it for the owner (2026-12-03), never for a model: who the vault's token belongs to
/// and what GitHub says of it, where AG1 Sharp's app is installed, and the owner's repositories and organisations. Every request goes
/// through the Host's <see cref="GitHubClient"/>, so re-reading an unchanged page costs GitHub's rate limit nothing.
/// </summary>
internal sealed class GitHubAccount(GitHubClient client, GitHubKnown known)
{
    /// <summary>The most repositories read: ten pages of a hundred.</summary>
    public const int MaxRepositories = 1_000;

    /// <summary>The most installations whose selected repositories are read.</summary>
    private const int MaxInstallations = 20;

    /// <summary>Who the token belongs to, with its scopes and expiry as GitHub reports them; <c>Accepted</c> false when GitHub refused it.</summary>
    /// <exception cref="Ag1Exception">GitHub could not be reached, or answered what this does not read.</exception>
    public async Task<GitHubWho> WhoAsync(CancellationToken cancellationToken, string? candidate = null)
    {
        GitHubAnswer answer = candidate is null
            ? await GetAsync("/user", cancellationToken).ConfigureAwait(false)
            : await client.CheckCandidateAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (answer.Status == 401)
        {
            return new GitHubWho(false, null, null, [], null);
        }

        using JsonDocument? document = Parse(answer);
        if (!answer.Succeeded || document is null)
        {
            throw Failed(answer.Problem ?? string.Create(CultureInfo.InvariantCulture, $"GitHub answered {answer.Status} when asked who the token belongs to."));
        }

        string? scopes = answer.Header("X-OAuth-Scopes");
        return new GitHubWho(
            true,
            CatalogText.Clean(CatalogText.Member(document.RootElement, "login"), 100),
            CatalogText.Clean(CatalogText.Member(document.RootElement, "name"), 100),
            scopes is null ? [] : [.. scopes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(32)],
            CatalogText.Clean(answer.Header("github-authentication-token-expiration"), 64),
            document.RootElement.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long number) && number > 0 ? number : null);
    }

    /// <summary>Where AG1 Sharp's app is installed, each with the repositories it covers when it covers selected ones; kept for the failure sentences.</summary>
    /// <exception cref="Ag1Exception">GitHub could not be reached, or refused.</exception>
    public async Task<IReadOnlyList<GitHubInstallation>> InstallationsAsync(CancellationToken cancellationToken)
    {
        int identity = client.Account;
        GitHubAnswer answer = await GetAsync("/user/installations?per_page=100", cancellationToken, identity).ConfigureAwait(false);
        using JsonDocument? document = Parse(answer);
        if (!answer.Succeeded || document?.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("installations", out JsonElement listed) || listed.ValueKind != JsonValueKind.Array)
        {
            throw Failed(answer.Problem ?? string.Create(CultureInfo.InvariantCulture, $"GitHub answered {answer.Status} when asked where AG1 Sharp's app is installed."));
        }

        var installations = new List<GitHubInstallation>();
        foreach (JsonElement item in listed.EnumerateArray().Take(MaxInstallations))
        {
            if (!item.TryGetProperty("id", out JsonElement id) || !id.TryGetInt64(out long number) || !item.TryGetProperty("account", out JsonElement account)
                || CatalogText.Member(account, "login") is not { } login || !GitHubAccessPolicy.IsName(login))
            {
                continue;
            }

            bool all = string.Equals(CatalogText.Member(item, "repository_selection"), "all", StringComparison.Ordinal);
            string page = CatalogText.Member(item, "html_url") is { } given && given.StartsWith(GitHubApp.Web + "/", StringComparison.Ordinal)
                ? given
                : string.Create(CultureInfo.InvariantCulture, $"{GitHubApp.Web}/settings/installations/{number}");
            IReadOnlyList<string>? repositories = all ? null : await SelectedAsync(number, identity, cancellationToken).ConfigureAwait(false);
            installations.Add(new GitHubInstallation(number, login, string.Equals(CatalogText.Member(account, "type"), "Organization", StringComparison.Ordinal), all, repositories, page, Permissions(item)));
        }

        known.Installed(identity, installations);
        return installations;
    }

    /// <summary>The owner's repositories, most recently pushed first, at most <see cref="MaxRepositories"/>, and whether there were more.</summary>
    /// <exception cref="Ag1Exception">GitHub could not be reached, or refused the token.</exception>
    public async Task<(IReadOnlyList<GitHubRepository> Repositories, bool More)> RepositoriesAsync(CancellationToken cancellationToken)
    {
        int identity = client.Account;
        var repositories = new List<GitHubRepository>();
        for (int page = 1; page <= MaxRepositories / 100; page++)
        {
            string path = string.Create(CultureInfo.InvariantCulture, $"/user/repos?per_page=100&page={page}&sort=pushed&affiliation=owner,collaborator,organization_member");
            GitHubAnswer answer = await GetAsync(path, cancellationToken, identity).ConfigureAwait(false);
            using JsonDocument? document = Parse(answer);
            if (!answer.Succeeded || document?.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw Failed(answer.Problem ?? string.Create(CultureInfo.InvariantCulture, $"GitHub answered {answer.Status} when asked for your repositories."));
            }

            int before = repositories.Count;
            repositories.AddRange(document.RootElement.EnumerateArray().Select(Repository).OfType<GitHubRepository>());
            foreach (GitHubRepository repository in repositories.Skip(before))
            {
                known.Saw(identity, repository.FullName, repository.Private);
            }

            if (document.RootElement.GetArrayLength() < 100)
            {
                return (repositories, false);
            }

            if (repositories.Count == before)
            {
                break;
            }
        }

        return (repositories, true);
    }

    /// <summary>The organisations the owner belongs to, by login.</summary>
    public async Task<IReadOnlyList<string>> OrganisationsAsync(CancellationToken cancellationToken, int? identity = null)
    {
        GitHubAnswer answer = await GetAsync("/user/orgs?per_page=100", cancellationToken, identity).ConfigureAwait(false);
        using JsonDocument? document = Parse(answer);
        return answer.Succeeded && document?.RootElement.ValueKind == JsonValueKind.Array
            ? [.. document.RootElement.EnumerateArray().Select(static org => CatalogText.Member(org, "login")).OfType<string>().Where(GitHubAccessPolicy.IsName)]
            : [];
    }

    private async Task<IReadOnlyList<string>?> SelectedAsync(long installation, int identity, CancellationToken cancellationToken)
    {
        GitHubAnswer answer = await GetAsync(string.Create(CultureInfo.InvariantCulture, $"/user/installations/{installation}/repositories?per_page=100"), cancellationToken, identity).ConfigureAwait(false);
        using JsonDocument? document = Parse(answer);
        if (!answer.Succeeded || document?.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("repositories", out JsonElement listed) || listed.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        GitHubRepository[] repositories = [.. listed.EnumerateArray().Select(Repository).OfType<GitHubRepository>()];
        foreach (GitHubRepository repository in repositories)
        {
            known.Saw(identity, repository.FullName, repository.Private);
        }

        return [.. repositories.Select(static repository => repository.FullName)];
    }

    private static Dictionary<string, string> Permissions(JsonElement installation)
    {
        var permissions = new Dictionary<string, string>(StringComparer.Ordinal);
        if (installation.TryGetProperty("permissions", out JsonElement given) && given.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty permission in given.EnumerateObject().Take(64))
            {
                if (permission.Value.ValueKind == JsonValueKind.String && permission.Value.GetString() is "read" or "write" && permission.Name.All(static c => char.IsAsciiLetterLower(c) || c == '_'))
                {
                    permissions[permission.Name] = permission.Value.GetString()!;
                }
            }
        }

        return permissions;
    }

    private static GitHubRepository? Repository(JsonElement repository)
    {
        string? full = CatalogText.Member(repository, "full_name");
        if (full is null || full.Split('/') is not [{ } owner, { } name] || !GitHubAccessPolicy.IsName(owner) || !GitHubAccessPolicy.IsName(name))
        {
            return null;
        }

        JsonElement permissions = repository.TryGetProperty("permissions", out JsonElement given) ? given : default;
        string permission = CatalogText.Flag(permissions, "admin") ? "admin" : CatalogText.Flag(permissions, "push") ? "write" : "read";
        return new GitHubRepository(full, CatalogText.Flag(repository, "private"), CatalogText.Clean(CatalogText.Member(repository, "description"), 200), permission);
    }

    private Task<GitHubAnswer> GetAsync(string path, CancellationToken cancellationToken, int? identity = null) =>
        client.SendAsync("GET", path, "application/vnd.github+json", body: null, GitHubActionClass.Read, repository: null, cancellationToken, identity);

    private static JsonDocument? Parse(GitHubAnswer answer)
    {
        try
        {
            return answer.Body.Length == 0 ? null : JsonDocument.Parse(answer.Body, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Ag1Exception Failed(string why) => new(ErrorCodes.GitHubConnectFailed, why);
}
