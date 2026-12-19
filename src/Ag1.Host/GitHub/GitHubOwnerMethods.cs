using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;

namespace Ag1.Host.GitHub;

/// <summary>
/// <c>github.status</c>, <c>github.connect.start|poll|cancel</c>, <c>github.disconnect</c>, <c>github.repos.list</c>,
/// <c>github.access.read|set</c> and <c>github.activity.list|clear</c> (the owner's request of 2026-12-03). The repositories are read from
/// GitHub at most every two minutes unless the owner asks again, and searched and paged here.
/// </summary>
internal sealed class GitHubOwnerMethods(GitHubConnector connector, GitHubAccount account, GitHubAccessStore access, GitHubActivity activity, TimeProvider time)
{
    /// <summary>How long the repositories read are kept.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(2);

    private const int PageSize = 30;
    private Listing? _listing;

    /// <summary>Answers one method of the family; <paramref name="home"/> is the folder the GitHub CLI is started for.</summary>
    public async Task<JsonElement> DispatchAsync(string method, JsonElement? body, Func<CancellationToken, Task<WorkspaceId>> home, CancellationToken cancellationToken) => method switch
    {
        GitHubMethods.Status => IpcBody.Encode(await connector.StatusAsync(IpcBody.Decode<GitHubStatusRequestBody>(body).Check == true, cancellationToken).ConfigureAwait(false)),
        GitHubMethods.ConnectStart => IpcBody.Encode(await connector.StartAsync(IpcBody.Decode<GitHubConnectStartBody>(body).Way, home, cancellationToken).ConfigureAwait(false)),
        GitHubMethods.ConnectPoll => IpcBody.Encode(await connector.PollAsync(IpcBody.Decode<GitHubFlowBody>(body).FlowId, cancellationToken).ConfigureAwait(false)),
        GitHubMethods.ConnectCancel => IpcBody.Encode(await connector.CancelAsync(IpcBody.Decode<GitHubFlowBody>(body).FlowId).ConfigureAwait(false)),
        GitHubMethods.Disconnect => IpcBody.Encode(await DisconnectAsync(cancellationToken).ConfigureAwait(false)),
        GitHubMethods.ReposList => IpcBody.Encode(await ReposAsync(IpcBody.Decode<GitHubReposListBody>(body), cancellationToken).ConfigureAwait(false)),
        GitHubMethods.AccessRead => IpcBody.Encode(access.Body()),
        GitHubMethods.AccessSet => IpcBody.Encode(access.Set(IpcBody.Decode<GitHubAccessBody>(body), requireRevision: true)),
        GitHubMethods.ActivityList => IpcBody.Encode(activity.List(body is null ? new GitHubActivityListBody() : IpcBody.Decode<GitHubActivityListBody>(body))),
        GitHubMethods.ActivityClear => IpcBody.Encode(Cleared()),
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "Not a method of the GitHub family."),
    };

    private GitHubActivityBody Cleared()
    {
        activity.Clear();
        return activity.List(new GitHubActivityListBody());
    }

    /// <summary>A page of the owner's repositories, searched, each with what the table gives every model on it.</summary>
    public async Task<GitHubReposBody> ReposAsync(GitHubReposListBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!await connector.ConnectedAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "GitHub is not connected. Connect it first, then your repositories are listed here.");
        }

        Listing listing = await ListingAsync(body.Refresh == true, cancellationToken).ConfigureAwait(false);
        string[] words = Mcp.Catalog.CatalogSearch.Words(body.Query);
        GitHubRepository[] matched = [.. listing.Repositories.Where(repository => words.All(word =>
            repository.FullName.Contains(word, StringComparison.OrdinalIgnoreCase) || (repository.Description?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)))];
        int pages = Math.Max(1, (matched.Length + PageSize - 1) / PageSize);
        int page = Math.Clamp(body.Page ?? 1, 1, pages);
        // The level the rules give every model; the caps for models on this PC and cloud models are shown and applied on their own.
        GitHubAccessPolicy policy = access.Policy with { Caps = null };
        GitHubRepoBody[] shown = [.. matched.Skip((page - 1) * PageSize).Take(PageSize).Select(repository => new GitHubRepoBody(
            repository.FullName,
            repository.Private,
            GitHubAccessStore.Word(policy.Resolve(repository.FullName, model: null)),
            policy.Rules.Any(rule => string.Equals(rule.Repository, repository.FullName, StringComparison.OrdinalIgnoreCase)),
            repository.Permission,
            repository.Description))];
        string? note = listing.More ? string.Create(CultureInfo.InvariantCulture, $"Only your {GitHubAccount.MaxRepositories:N0} most recently pushed repositories are listed; a rule can still name any other.") : null;
        return new GitHubReposBody(shown, listing.Owners, matched.Length, page, pages, listing.At.ToString("O", CultureInfo.InvariantCulture), note);
    }

    private async Task<GitHubStatusBody> DisconnectAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref _listing, null);
        return await connector.DisconnectAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Listing> ListingAsync(bool refresh, CancellationToken cancellationToken)
    {
        int accountId = connector.Account;
        if (!refresh && Volatile.Read(ref _listing) is { } kept && kept.Account == accountId && time.GetUtcNow() - kept.At < Kept)
        {
            return kept;
        }

        (IReadOnlyList<GitHubRepository> repositories, bool more) = await account.RepositoriesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> organisations = await account.OrganisationsAsync(cancellationToken, accountId).ConfigureAwait(false);
        string[] owners = [.. repositories.Select(static repository => repository.FullName[..repository.FullName.IndexOf('/', StringComparison.Ordinal)]).Concat(organisations).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        if (connector.Account != accountId)
        {
            throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "The GitHub account changed. Refresh your repositories.");
        }

        var listing = new Listing(repositories, owners, more, time.GetUtcNow(), accountId);
        Volatile.Write(ref _listing, listing);
        return listing;
    }

    private sealed record Listing(IReadOnlyList<GitHubRepository> Repositories, IReadOnlyList<string> Owners, bool More, DateTimeOffset At, int Account);
}
