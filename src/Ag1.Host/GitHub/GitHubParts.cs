using Ag1.Domain.GitHub;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.GitHub.Git;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.GitHub;

/// <summary>
/// The Host's GitHub, composed once (2026-12-03): the connection and its tokens, the one sender every request goes through, what is known
/// of the owner's installations and repositories, the record of what models did, the access table, and the owner's methods. Every
/// session's GitHub (<see cref="SessionAsync"/>) shares them.
/// </summary>
internal sealed class GitHubParts
{
    /// <summary>The parts for the data directory <paramref name="dataDirectory"/>.</summary>
    /// <param name="dataDirectory">The Host's data directory.</param>
    /// <param name="egress">Where requests to GitHub are sent.</param>
    /// <param name="secrets">The vault the tokens are written to.</param>
    /// <param name="vault">The vault the tokens are read from.</param>
    /// <param name="programs">How the GitHub CLI is started.</param>
    /// <param name="find">Where a program is installed; null for not installed.</param>
    /// <param name="time">The clock.</param>
    /// <param name="clientId">The GitHub app's client id built in; null for none (tests).</param>
    public GitHubParts(string dataDirectory, IEgressClient egress, ISecretStore secrets, ISecretVault vault, IUserPrograms programs, Func<string, string?> find, TimeProvider time, string? clientId = GitHubApp.ClientId)
    {
        Time = time;
        DataDirectory = dataDirectory;
        Store = new GitHubConnectionStore(dataDirectory, clientId);
        var staging = vault as Providers.StagingVault ?? new Providers.StagingVault(vault);
        Tokens = new GitHubTokens(Store, secrets, vault, egress, RereadAsync, time);
        Known = new GitHubKnown(Tokens);
        Client = new GitHubClient(egress, Tokens, Store, Known, time);
        Git = new GitHubGit(new GitHubWire(egress, Tokens, Store, Known), Client, Known);
        Account = new GitHubAccount(Client, Known);
        Activity = new GitHubActivity(dataDirectory);
        Access = new GitHubAccessStore(dataDirectory, time);
        Connector = new GitHubConnector(Store, Tokens, staging, Account, Known, Client, egress, programs, find, time);
        Methods = new GitHubOwnerMethods(Connector, Account, Access, Activity, time);
        Vault = vault;

        // A renewal only runs after the constructed client has received a refusal.
        Task<char[]?> RereadAsync(GitHubConnection connection, CancellationToken token) =>
            GitHubCliFlow.ReplacementAsync(connection, programs, find("gh.exe"), staging, Account!, token);
    }

    /// <summary>The connection as it was made.</summary>
    public GitHubConnectionStore Store { get; }

    /// <summary>What is known of installations and repositories.</summary>
    public GitHubKnown Known { get; }

    /// <summary>The tokens in the vault.</summary>
    public GitHubTokens Tokens { get; }

    /// <summary>The one sender.</summary>
    public GitHubClient Client { get; }

    /// <summary>The owner's account.</summary>
    public GitHubAccount Account { get; }

    /// <summary>The record of what models did.</summary>
    public GitHubActivity Activity { get; }

    /// <summary>The access table.</summary>
    public GitHubAccessStore Access { get; }

    /// <summary>Connecting and disconnecting.</summary>
    public GitHubConnector Connector { get; }

    /// <summary>The owner's methods.</summary>
    public GitHubOwnerMethods Methods { get; }

    /// <summary>Pushes and fetches through git's own exchange with github.com (stage 2).</summary>
    public GitHubGit Git { get; }

    private ISecretVault Vault { get; }

    private string DataDirectory { get; }

    private TimeProvider Time { get; }

    /// <summary>Told what changed; the Host sends <c>github.changed</c>.</summary>
    public Action<string>? Changed
    {
        get => Connector.Changed;
        set
        {
            Connector.Changed = value;
            Tokens.Changed = value;
            Activity.Changed = value;
            Access.Changed = value is null ? null : () => value(Contracts.Ipc.GitHubChanges.Access);
        }
    }

    /// <summary>
    /// A session's GitHub, or null while the vault holds no token or the Host runs offline, where it could reach nothing (plan revision
    /// 114, C13): its every request asked of the owner's table for the session's model as it is at that request, with the repositories of
    /// the folder it works in (<paramref name="root"/>) as the chat's own, and recorded for the owner.
    /// </summary>
    public async Task<IGitHub?> SessionAsync(bool offline, Func<GitHubModel?> model, string? root, string? session, CancellationToken cancellationToken)
    {
        if (offline)
        {
            return null;
        }

        using SecretValue? token = await Vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
        if (token is null)
        {
            return null;
        }

        // A fetch's pack is written for git in the write container, into that container's scratch folder, where the Host makes it.
        string? inbox = session is null ? null : Path.Combine(DataDirectory, "sessions", session, "scratch-t2");
        return new GitHubApi(Client, () => Access.Policy, model, GitHubFolders.Of(root), Known, Activity, session, Time) { Git = Git, Inbox = () => inbox };
    }
}
