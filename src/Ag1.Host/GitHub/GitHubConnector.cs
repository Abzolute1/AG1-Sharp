using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.GitHub;

/// <summary>
/// Connecting GitHub without pasting a token (the owner's request of 2026-12-03), in this order: AG1 Sharp's own GitHub App, signed in with
/// a one-time code on GitHub's page, its eight-hour token renewed by the Host for six months; the GitHub CLI's browser sign-in, when the
/// CLI is installed; a pasted fine-grained token, last. Whichever way, the token is kept in the vault under the reference the
/// <c>github</c> tool sends (<c>provider/github</c>), checked with GitHub before it is kept, and never written to a file or a log.
/// Disconnecting removes AG1 Sharp's own copy and says where on GitHub the grant itself is removed.
/// </summary>
internal sealed class GitHubConnector(GitHubConnectionStore store, GitHubTokens tokens, ISecretVault vault, GitHubAccount account, GitHubKnown known, GitHubClient client, IEgressClient egress, IUserPrograms programs, Func<string, string?> find, TimeProvider time)
{
    private const string Waiting = "waiting";
    private const string Connected = "connected";

    private readonly Dictionary<string, GitHubFlow> _flows = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private int _next;
    private readonly Providers.StagingVault _staging = vault as Providers.StagingVault ?? new Providers.StagingVault(vault);

    public int Account => tokens.Account;

    /// <summary>Told what changed (one of <see cref="GitHubChanges"/>); the Host sends <c>github.changed</c>.</summary>
    public Action<string>? Changed { get; set; }

    /// <summary>Whether the vault holds AG1 Sharp's copy of a token.</summary>
    public async Task<bool> ConnectedAsync(CancellationToken cancellationToken)
    {
        using Domain.Secrets.SecretValue? token = await vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
        return token is not null;
    }

    /// <summary>The connection's status; with <paramref name="check"/>, GitHub is asked about the token, and where the app is installed, now.</summary>
    public async Task<GitHubStatusBody> StatusAsync(bool check, CancellationToken cancellationToken)
    {
        bool connected = await ConnectedAsync(cancellationToken).ConfigureAwait(false);
        GitHubConnection? connection = connected ? store.Connection : null;
        if (connection is not null && !await tokens.KeptAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            // A token was pasted since this connection was made: it is the connection now, and nothing renews it.
            connection = null;
            check = true;
        }

        if (connected && (check || connection?.Login is null))
        {
            connection = await CheckAsync(connection ?? new GitHubConnection(GitHubWays.Token, null, null, [], null, null, null, null, null), cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<GitHubInstallation>? installations = null;
        if (connection is { Way: GitHubWays.Device, Problem: null } && connection.Scopes.Count == 0)
        {
            installations = known.Installations;
            if (check || installations is null)
            {
                try
                {
                    installations = await account.InstallationsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Ag1Exception unread)
                {
                    connection = connection with { Problem = unread.Message };
                }
            }
        }

        return Body(connection, installations);
    }

    /// <summary>Begins connecting by <paramref name="way"/>, or by the first way available.</summary>
    /// <exception cref="Ag1Exception">No way is available, or the one asked for is not.</exception>
    public async Task<GitHubConnectBody> StartAsync(string? way, Func<CancellationToken, Task<WorkspaceId>> home, CancellationToken cancellationToken)
    {
        IReadOnlyList<GitHubWayBody> ways = Ways();
        GitHubWayBody chosen = (way is null ? ways.FirstOrDefault(static candidate => candidate.Available && !string.Equals(candidate.Id, GitHubWays.Token, StringComparison.Ordinal)) : ways.FirstOrDefault(candidate => string.Equals(candidate.Id, way, StringComparison.Ordinal)))
            ?? throw Failed(way is null ? "The GitHub CLI is not installed on this PC, so there is no browser sign-in to use. " + ways[1].Detail + " Or paste a fine-grained token." : $"'{way}' is not a way to connect: choose {GitHubWays.Device} or {GitHubWays.Cli}.");
        if (!chosen.Available || string.Equals(chosen.Id, GitHubWays.Token, StringComparison.Ordinal))
        {
            throw Failed(chosen.Detail);
        }

        string id = "g" + Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture);
        GitHubFlow flow = string.Equals(chosen.Id, GitHubWays.Device, StringComparison.Ordinal)
            ? await GitHubDeviceFlow.StartAsync(id, egress, time, store.ClientId!, cancellationToken).ConfigureAwait(false)
            : await GitHubCliFlow.StartAsync(id, programs, await home(cancellationToken).ConfigureAwait(false), find("gh.exe")!, time, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _flows[id] = flow;
        }

        Changed?.Invoke(GitHubChanges.Connecting);
        return flow.Code is null ? await PollAsync(id, cancellationToken).ConfigureAwait(false) : Body(flow, GitHubFlowStep.Waiting(Lead(flow)));
    }

    /// <summary>Where a connection being made stands; once GitHub issued the token, it is checked and kept, and the flow ends.</summary>
    public async Task<GitHubConnectBody> PollAsync(string id, CancellationToken cancellationToken)
    {
        int seen = tokens.Generation;
        GitHubFlow flow = Find(id);
        GitHubFlowStep step = await flow.PollAsync(cancellationToken).ConfigureAwait(false);
        GitHubFlowStep issued = step;
        if (step.Token is { } token)
        {
            try
            {
                await KeepAsync(token, step.Refresh, flow.Way, cancellationToken, step.AccessSeconds, step.RefreshSeconds, (flow as GitHubCliFlow)?.Workspace, seen, id).ConfigureAwait(false);
            }
            catch (Ag1Exception refused)
            {
                step = GitHubFlowStep.Failed(refused.Message);
            }
            finally
            {
                issued.Clear();
            }
        }

        if (!string.Equals(step.State, Waiting, StringComparison.Ordinal))
        {
            await EndAsync(id).ConfigureAwait(false);
            Changed?.Invoke(string.Equals(step.State, Connected, StringComparison.Ordinal) ? GitHubChanges.Connected : GitHubChanges.Connecting);
        }

        GitHubStatusBody? status = string.Equals(step.State, Connected, StringComparison.Ordinal) ? await StatusAsync(check: false, cancellationToken).ConfigureAwait(false) : null;
        return Body(flow, step with { Token = null, Refresh = null }) with { Status = status };
    }

    /// <summary>Stops a connection being made; nothing is kept.</summary>
    public async Task<GitHubConnectBody> CancelAsync(string id)
    {
        GitHubFlow flow = Find(id);
        await EndAsync(id).ConfigureAwait(false);
        Changed?.Invoke(GitHubChanges.Connecting);
        return Body(flow, new GitHubFlowStep("cancelled", "Stopped. Nothing was connected.")) with { Code = null, Page = null };
    }

    /// <summary>Removes AG1 Sharp's copy of the tokens, and says what stays on GitHub and where it is removed.</summary>
    public async Task<GitHubStatusBody> DisconnectAsync(CancellationToken cancellationToken)
    {
        string? way = await ConnectedAsync(cancellationToken).ConfigureAwait(false) ? store.Connection?.Way ?? GitHubWays.Token : null;
        await tokens.ForgetAsync(cancellationToken).ConfigureAwait(false);
        string[] flows;
        lock (_gate)
        {
            flows = [.. _flows.Keys];
        }

        foreach (string id in flows)
        {
            await EndAsync(id).ConfigureAwait(false);
        }

        known.Clear();
        client.Forget();
        Changed?.Invoke(GitHubChanges.Disconnected);
        (string next, IReadOnlyList<GitHubLinkBody> links) = GitHubStatusWords.Left(way);
        return (await StatusAsync(check: false, cancellationToken).ConfigureAwait(false)) with { Next = next, Links = links };
    }

    /// <summary>Keeps <paramref name="token"/> as AG1 Sharp's copy once GitHub accepts it, and records as whom and how.</summary>
    /// <exception cref="Ag1Exception">GitHub did not accept it; nothing is kept.</exception>
    public Task KeepAsync(char[] token, string way, CancellationToken cancellationToken) => KeepAsync(token, null, way, cancellationToken);

    /// <summary>
    /// Keeps <paramref name="token"/>, and for an expiring sign-in <paramref name="refresh"/>, once GitHub accepts the token; records as whom,
    /// how, until when, and for the GitHub CLI the folder it is read again in.
    /// </summary>
    /// <exception cref="Ag1Exception">GitHub did not accept it; nothing is kept.</exception>
    public async Task KeepAsync(char[] token, char[]? refresh, string way, CancellationToken cancellationToken, int? accessSeconds = null, int? refreshSeconds = null, WorkspaceId? workspace = null, int? expected = null, string? flowId = null)
    {
        ArgumentNullException.ThrowIfNull(token);
        int seen = expected ?? tokens.Generation;
        using var value = new Domain.Secrets.SecretValue(token);
        using Providers.StagingVault.Staged candidate = _staging.Stage(value);
        string digest = GitHubTokens.Digest(token);
        DateTimeOffset now = time.GetUtcNow();
        var fresh = new GitHubConnection(way, null, null, [], null, null, Iso(now), null, null)
        {
            TokenDigest = digest,
            AccessExpiresAt = accessSeconds is { } lasts && refresh is not null ? Iso(now.AddSeconds(lasts)) : null,
            RefreshExpiresAt = refreshSeconds is { } stays && refresh is not null ? Iso(now.AddSeconds(stays)) : null,
            CliWorkspace = workspace?.ToString(),
            ClientId = string.Equals(way, GitHubWays.Device, StringComparison.Ordinal) ? store.ClientId : null,
        };
        GitHubConnection checkedNow = await CheckAsync(fresh, cancellationToken, candidate.Reference).ConfigureAwait(false);
        if (checkedNow.Problem is { } problem)
        {
            throw Failed(problem + " Nothing was kept.");
        }

        if (flowId is not null)
        {
            _ = Find(flowId);
        }

        if (!await tokens.CommitAsync(seen, null, checkedNow, token, refresh, cancellationToken).ConfigureAwait(false))
        {
            throw Failed("Your GitHub connection changed. Start sign-in again.");
        }

        known.Clear();
        client.Forget();
    }

    /// <summary>Asks GitHub who the vault's token belongs to, and records what it said with what was known of the connection.</summary>
    private async Task<GitHubConnection> CheckAsync(GitHubConnection known, CancellationToken cancellationToken, string? candidate = null)
    {
        GitHubConnection? before = store.Connection;
        string now = Iso(time.GetUtcNow());
        string? kind = await KindAsync(known.Way, candidate, cancellationToken).ConfigureAwait(false);
        GitHubConnection connection;
        try
        {
            GitHubWho who = await account.WhoAsync(cancellationToken, candidate).ConfigureAwait(false);
            if (candidate is not null && who.Accepted && string.IsNullOrWhiteSpace(who.Login))
            {
                return known with { TokenKind = kind, Problem = "GitHub did not confirm the account name. Try signing in again." };
            }

            connection = who.Accepted
                ? known with { Login = who.Login, Name = who.Name, UserId = who.Id, Scopes = who.Scopes, TokenKind = kind, ExpiresAt = who.ExpiresAt, ConnectedAt = known.ConnectedAt ?? now, CheckedAt = now, Problem = null }
                : known with { TokenKind = kind, ConnectedAt = known.ConnectedAt ?? now, CheckedAt = now, Problem = (candidate is null ? store.Connection?.Problem : null) ?? "GitHub no longer accepts this token. Connect GitHub again." };
        }
        catch (Ag1Exception unreachable)
        {
            return known with { TokenKind = kind, Problem = "GitHub could not be asked about the sign-in just now: " + unreachable.Message };
        }

        if (connection.TokenDigest is null)
        {
            using Domain.Secrets.SecretValue? held = await vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
            connection = connection with { TokenDigest = held?.Use(static span => GitHubTokens.Digest(span)) };
        }

        if (candidate is null && !store.TryUpdate(before, connection))
        {
            return store.Connection ?? throw Failed("Your GitHub connection changed. Check again.");
        }

        return connection;
    }

    /// <summary>The kind of the vault's token in words, from its prefix.</summary>
    private async Task<string?> KindAsync(string way, string? candidate, CancellationToken cancellationToken)
    {
        using Domain.Secrets.SecretValue? token = await _staging.TryGetAsync(candidate ?? GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
        string prefix = token?.Use(static span => span.Length >= 11 ? new string(span[..11]) : new string(span)) ?? string.Empty;
        return prefix switch
        {
            _ when prefix.StartsWith("github_pat_", StringComparison.Ordinal) => "Fine-grained personal access token",
            _ when prefix.StartsWith("ghp_", StringComparison.Ordinal) => "Classic personal access token",
            _ when prefix.StartsWith("gho_", StringComparison.Ordinal) => string.Equals(way, GitHubWays.Cli, StringComparison.Ordinal) ? "OAuth token of the GitHub CLI" : "OAuth token",
            _ when prefix.StartsWith("ghu_", StringComparison.Ordinal) => "GitHub App user token",
            "" => null,
            _ => "Token",
        };
    }

    private GitHubStatusBody Body(GitHubConnection? connection, IReadOnlyList<GitHubInstallation>? installations)
    {
        IReadOnlyList<GitHubWayBody> ways = Ways();
        if (connection is null)
        {
            return new GitHubStatusBody(false, "Not connected", [], ways);
        }

        string words = GitHubStatusWords.Way(connection.Way);
        bool app = string.Equals(connection.Way, GitHubWays.Device, StringComparison.Ordinal);
        List<GitHubLinkBody>? links = null;
        if (app && store.AppSlug is { } slug)
        {
            links = [new(installations is { Count: 0 } ? "Install AG1 Sharp on your repositories" : "Add an account or repositories on GitHub", GitHubApp.InstallPage(slug))];
        }

        return new GitHubStatusBody(
            true,
            connection.Login is { } login ? $"Connected as {login} with {words}" : "Connected",
            connection.Scopes,
            ways,
            connection.Login,
            connection.Name,
            connection.Way,
            connection.TokenKind,
            connection.EndsAt,
            connection.ConnectedAt,
            connection.CheckedAt,
            connection.Problem,
            words,
            GitHubStatusWords.Permissions(connection, installations),
            Renews: connection.RefreshExpiresAt is not null,
            Installations: installations?.Select(installation => GitHubStatusWords.Installation(installation, connection.Login)).ToList(),
            Links: links);
    }

    /// <summary>Each way to connect, in the order offered.</summary>
    private IReadOnlyList<GitHubWayBody> Ways()
    {
        bool device = store.ClientId is not null;
        string? gh = find("gh.exe");
        return
        [
            new(GitHubWays.Device, "Connect GitHub", device, device
                ? "Opens GitHub's page with a one-time code; there you choose which repositories AG1 Sharp's app may reach. AG1 Sharp never sees your password."
                : "AG1 Sharp's own GitHub app is not offered in this version."),
            new(GitHubWays.Cli, "Sign in with the GitHub CLI", gh is not null, gh is not null
                ? "Uses the GitHub CLI's browser sign-in; the CLI keeps its own sign-in and AG1 Sharp keeps a copy of its token."
                : "The GitHub CLI is not installed. Get it from https://cli.github.com, or run: winget install GitHub.cli"),
            new(GitHubWays.Token, "Paste a token", true, "Create a fine-grained token on GitHub limited to the repositories you choose, and paste it here."),
        ];
    }

    private static string Lead(GitHubFlow flow) => string.Equals(flow.Way, GitHubWays.Device, StringComparison.Ordinal)
        ? $"Enter the code {flow.Code} on GitHub's page and approve AG1 Sharp. This updates by itself once you have."
        : $"Enter the code {flow.Code} on the GitHub page that opened in your browser and approve the GitHub CLI. This updates by itself once you have.";

    private static GitHubConnectBody Body(GitHubFlow flow, GitHubFlowStep step) => new(
        flow.Id,
        flow.Way,
        step.State,
        step.Message,
        string.Equals(step.State, Waiting, StringComparison.Ordinal) ? flow.Code : null,
        string.Equals(step.State, Waiting, StringComparison.Ordinal) && flow.Code is not null ? GitHubFlow.DevicePage : null,
        flow.ExpiresAt?.ToString("O", CultureInfo.InvariantCulture),
        flow.IntervalSeconds);

    private GitHubFlow Find(string id)
    {
        lock (_gate)
        {
            return _flows.GetValueOrDefault(id) ?? throw Failed("That connection is not being made any more. Start again.");
        }
    }

    private async Task EndAsync(string id)
    {
        GitHubFlow? flow;
        lock (_gate)
        {
            _flows.Remove(id, out flow);
        }

        if (flow is not null)
        {
            await flow.EndAsync().ConfigureAwait(false);
        }
    }

    private static string Iso(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);

    private static Ag1Exception Failed(string why) => new(ErrorCodes.GitHubConnectFailed, why);
}
