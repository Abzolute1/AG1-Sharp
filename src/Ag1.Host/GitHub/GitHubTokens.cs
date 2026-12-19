using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.GitHub;

/// <summary>
/// AG1 Sharp's GitHub tokens in the vault (2026-12-03): the access token under <c>provider/github</c>, which the egress reads at every
/// send, and for an expiring sign-in the refresh token under <c>provider/github-refresh</c>. An expiring access token (eight hours) is
/// renewed before it ends and when GitHub refuses it; the GitHub CLI's copy is read again from the CLI when GitHub refuses it. Renewing is
/// single-flight: a refresh makes GitHub drop the old pair, so two at once would sign the owner out; the second caller waits and takes the
/// first one's tokens. A token the owner pasted since is never overwritten. When the refresh token itself has ended, the connection says
/// so and nothing is renewed. No token is ever written to a file or a log.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Host-lifetime async semaphore. No wait handle is created and renewal tasks may outlive their callers.")]
internal sealed class GitHubTokens(GitHubConnectionStore store, ISecretStore secrets, ISecretVault vault, IEgressClient egress, Func<GitHubConnection, CancellationToken, Task<char[]?>> reread, TimeProvider time)
{
    /// <summary>The vault's name for the refresh token.</summary>
    public const string RefreshRef = "github-refresh";

    /// <summary>How long before its end an expiring access token is renewed.</summary>
    public static readonly TimeSpan Early = TimeSpan.FromMinutes(5);

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _commit = new(1, 1);
    private Task<bool>? _renewing;
    private int _renewingAt;
    private int _account;
    private int _lastSignIn;

    public int Account => Volatile.Read(ref _account);
    private int _generation;

    /// <summary>Told when renewing failed and the owner must connect again; the Host sends <c>github.changed</c>.</summary>
    public Action<string>? Changed { get; set; }

    /// <summary>How many times the token was renewed; a caller that saw a refusal passes the number it sent with.</summary>
    public int Generation => Volatile.Read(ref _generation);

    /// <summary>Renews an expiring access token that ends within <see cref="Early"/>; anything else is left as it is.</summary>
    public async Task ReadyAsync(CancellationToken cancellationToken)
    {
        if (store.Connection is { Way: GitHubWays.Device, AccessExpiresAt: { } ends, Problem: null } && Parse(ends) is { } at && at - time.GetUtcNow() < Early)
        {
            _ = await RenewAsync(Generation, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Renews the token after GitHub refused the one sent at <paramref name="seen"/>: refreshes an expiring sign-in, reads the GitHub CLI's
    /// token again. True when a newer token is in the vault (made by this call or by one that ran meanwhile).
    /// </summary>
    public Task<bool> RenewAsync(int seen, CancellationToken cancellationToken)
    {
        Task<bool> renewing;
        lock (_gate)
        {
            if (Generation != seen)
            {
                return Task.FromResult(store.Connection is not null && seen >= Volatile.Read(ref _lastSignIn));
            }

            // One renewal at a time; a caller that comes while one runs waits for it and takes its outcome. The renewal itself is not
            // cancelled by any one caller, since the others wait for it; each caller stops waiting when its own token is cancelled.
            if (_renewingAt != seen || _renewing is not { IsCompleted: false })
            {
                _renewingAt = seen;
                _renewing = RenewOnceAsync(seen);
            }

            renewing = _renewing;
        }

        return renewing.WaitAsync(cancellationToken);
    }

    private async Task<bool> RenewOnceAsync(int seen)
    {
        await Task.Yield();
        if (store.Connection is not { } connection || Generation != seen || !await KeptAsync(connection, CancellationToken.None).ConfigureAwait(false))
        {
            return false;
        }

        return connection.Way switch
        {
            GitHubWays.Device => await RefreshAsync(connection, seen, CancellationToken.None).ConfigureAwait(false),
            GitHubWays.Cli => await RereadAsync(connection, seen, CancellationToken.None).ConfigureAwait(false),
            _ => false,
        };
    }

    // Never wait on GitHub or gh while holding the commit lock. Recheck the exact
    // credential after the round trip and serialize the vault and metadata writes.
    public async Task<bool> CommitAsync(int seen, GitHubConnection? previous, GitHubConnection next, char[] access, char[]? refresh, CancellationToken cancellationToken)
    {
        await _commit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Generation != seen || (previous is not null &&
                (!string.Equals(store.Connection?.TokenDigest, previous.TokenDigest, StringComparison.Ordinal) || !await KeptAsync(previous, cancellationToken).ConfigureAwait(false))))
            {
                return false;
            }

            // A refresh and an access token are one local identity. Retain the old pair
            // only in disposable memory until the new metadata has reached disk.
            using SecretValue? oldAccess = await vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
            using SecretValue? oldRefresh = await vault.TryGetAsync(RefreshRef, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var newAccess = new SecretValue(access);
                using var newRefresh = refresh is null ? null : new SecretValue(refresh);
                await ReplaceAsync(newAccess, newRefresh).ConfigureAwait(false);
                store.Keep(next with { TokenDigest = Digest(access), RefreshDigest = refresh is null ? null : Digest(refresh) });
            }
            catch (Exception failed)
            {
                if (!await RestoreAsync(oldAccess, oldRefresh).ConfigureAwait(false))
                {
                    Interlocked.Increment(ref _account);
                    Volatile.Write(ref _lastSignIn, Interlocked.Increment(ref _generation));
                    throw new Ag1Exception(ErrorCodes.VaultFailed, "GitHub sign-in failed and the vault could not restore the previous credentials. Reconnect GitHub before using it.", failed);
                }

                throw;
            }

            if (previous is null)
            {
                Interlocked.Increment(ref _account);
                Volatile.Write(ref _lastSignIn, seen + 1);
            }

            Interlocked.Increment(ref _generation);
            return true;
        }
        finally
        {
            _commit.Release();
        }
    }

    private async Task<bool> RestoreAsync(SecretValue? access, SecretValue? refresh)
    {
        try
        {
            await ReplaceAsync(access, refresh).ConfigureAwait(false);
            return true;
        }
        catch (Exception failure) when (failure is Ag1Exception or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return false;
        }
    }

    // These are separate durable writes. Even if the process dies between them, including during rollback,
    // a surviving refresh token must never be paired with another account's access token.
    private async Task ReplaceAsync(SecretValue? access, SecretValue? refresh)
    {
        _ = await secrets.DeleteAsync(SecretNames.ProviderKind, RefreshRef, CancellationToken.None).ConfigureAwait(false);
        if (access is null)
        {
            _ = await secrets.DeleteAsync(SecretNames.ProviderKind, GitHubApi.SecretRef, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        _ = await secrets.SetAsync(SecretNames.ProviderKind, GitHubApi.SecretRef, access, CancellationToken.None).ConfigureAwait(false);
        if (refresh is not null)
        {
            _ = await secrets.SetAsync(SecretNames.ProviderKind, RefreshRef, refresh, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Deletes both tokens.</summary>
    public async Task ForgetAsync(CancellationToken cancellationToken)
    {
        await _commit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Interlocked.Increment(ref _account);
            Volatile.Write(ref _lastSignIn, Interlocked.Increment(ref _generation));
            await ReplaceAsync(null, null).ConfigureAwait(false);
            store.Keep(null);
        }
        finally
        {
            _commit.Release();
        }
    }

    /// <summary>Reconcile a replacement or removal through the vault, without inheriting the previous user's metadata.</summary>
    public async Task<(GitHubConnection? Connection, bool Changed, int Account)> ObserveAsync(CancellationToken cancellationToken)
    {
        await _commit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using SecretValue? held = await vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
            GitHubConnection? prior = store.Connection;
            string? digest = held?.Use(static token => Digest(token));
            if (digest is null ? prior is null : string.Equals(digest, prior?.TokenDigest, StringComparison.Ordinal))
            {
                return (prior, false, Account);
            }

            // A refresh token can only renew the access token it arrived with. An unrelated
            // replacement must establish who it belongs to before we show a name or scopes.
            GitHubConnection? next = digest is null ? null : new GitHubConnection(GitHubWays.Token, null, null, [], null, null, null, null, null) { TokenDigest = digest };
            store.Keep(next);
            Interlocked.Increment(ref _account);
            Volatile.Write(ref _lastSignIn, Interlocked.Increment(ref _generation));
            return (next, true, Account);
        }
        finally
        {
            _commit.Release();
        }
    }

    /// <summary>Whether the vault's access token is the one AG1 Sharp kept, not one the owner pasted since.</summary>
    public async Task<bool> KeptAsync(GitHubConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using SecretValue? token = await vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
        return token is not null && (connection.TokenDigest is null || string.Equals(token.Use(static span => Digest(span)), connection.TokenDigest, StringComparison.Ordinal));
    }

    /// <summary>The start of a token's SHA-256, in hex: enough to tell two tokens apart, nothing to rebuild one from.</summary>
    public static string Digest(ReadOnlySpan<char> token) => Egress.SecretFingerprint.Of(token);

    /// <summary>Reject replies and queued work that no longer belong to the account that started them.</summary>
    public void RequireAccount(int account)
    {
        if (account != Account)
        {
            throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "The GitHub account changed during this operation. Check its status before trying again.");
        }
    }

    /// <summary>
    /// Snapshot the connection only between complete credential commits. The network layer checks the
    /// fingerprint again when it looks up the secret, after validating the destination.
    /// </summary>
    public async Task<SecretHeader> AuthorizationAsync(int account, bool git, CancellationToken cancellationToken)
    {
        await _commit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireAccount(account);
            return new SecretHeader("Authorization", GitHubApi.SecretRef, git ? "Basic " : "Bearer ", git ? "x-access-token" : null)
            {
                ExpectedFingerprint = store.Connection?.TokenDigest,
            };
        }
        finally
        {
            _commit.Release();
        }
    }

    /// <summary>An ISO 8601 time, or null.</summary>
    public static DateTimeOffset? Parse(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset at) ? at : null;

    private async Task<bool> RefreshAsync(GitHubConnection connection, int seen, CancellationToken cancellationToken)
    {
        string? clientId = connection.ClientId ?? store.ClientId;
        if (clientId is null || Parse(connection.RefreshExpiresAt) is { } ends && ends <= time.GetUtcNow())
        {
            SignedOut(connection, clientId is null ? GitHubFailures.SignedOut : GitHubFailures.Ended);
            return false;
        }

        byte[]? form;
        await _commit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Generation != seen || !await KeptAsync(connection, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            using SecretValue? refresh = await vault.TryGetAsync(RefreshRef, cancellationToken).ConfigureAwait(false);
            form = refresh?.Use(span => connection.RefreshDigest is null || string.Equals(Digest(span), connection.RefreshDigest, StringComparison.Ordinal)
                ? Form(clientId, span)
                : null);
        }
        finally
        {
            _commit.Release();
        }

        if (form is null)
        {
            SignedOut(connection, GitHubFailures.SignedOut);
            return false;
        }

        GitHubFlowStep? issued;
        bool ended;
        try
        {
            using JsonDocument answer = await GitHubDeviceFlow.PostAsync(egress, "/login/oauth/access_token", form, cancellationToken).ConfigureAwait(false);
            issued = GitHubDeviceFlow.Issued(answer.RootElement);

            // GitHub's word for a refresh token that expired or was revoked (its documentation of refreshing user access tokens).
            ended = string.Equals(CatalogText.Member(answer.RootElement, "error"), "bad_refresh_token", StringComparison.Ordinal);
        }
        catch (Ag1Exception)
        {
            // GitHub could not be reached: the pair is unchanged and may be renewed at the next request.
            return false;
        }
        finally
        {
            Array.Clear(form);
        }

        if (issued is not { Token: { } access })
        {
            SignedOut(connection, ended ? GitHubFailures.Ended : GitHubFailures.SignedOut);
            return false;
        }

        try
        {
            string digest = Digest(access);
            DateTimeOffset now = time.GetUtcNow();
            return await CommitAsync(seen, connection, connection with
            {
                Problem = null,
                TokenDigest = digest,
                AccessExpiresAt = issued.AccessSeconds is { } lasts ? Iso(now.AddSeconds(lasts)) : null,
                RefreshExpiresAt = issued.RefreshSeconds is { } stays ? Iso(now.AddSeconds(stays)) : connection.RefreshExpiresAt,
            }, access, issued.Refresh, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            issued.Clear();
        }
    }

    private async Task<bool> RereadAsync(GitHubConnection connection, int seen, CancellationToken cancellationToken)
    {
        char[]? token = await reread(connection, cancellationToken).ConfigureAwait(false);
        if (token is null)
        {
            SignedOut(connection, GitHubFailures.SignedOut);
            return false;
        }

        try
        {
            return await CommitAsync(seen, connection, connection with { Problem = null }, token, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Array.Clear(token);
        }
    }

    private void SignedOut(GitHubConnection connection, string why)
    {
        if (store.TryUpdate(connection, connection with { Problem = why }))
        {
            Changed?.Invoke(GitHubChanges.Connected);
        }
    }

    /// <summary>The refresh form; null when the refresh token is not the letters, digits and underscores GitHub's tokens are made of.</summary>
    private static byte[]? Form(string clientId, ReadOnlySpan<char> refresh)
    {
        foreach (char c in refresh)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                return null;
            }
        }

        byte[] head = Encoding.ASCII.GetBytes($"client_id={Uri.EscapeDataString(clientId)}&grant_type=refresh_token&refresh_token=");
        byte[] form = new byte[head.Length + refresh.Length];
        head.CopyTo(form, 0);
        for (int index = 0; index < refresh.Length; index++)
        {
            form[head.Length + index] = (byte)refresh[index];
        }

        return form;
    }

    private static string Iso(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);
}
