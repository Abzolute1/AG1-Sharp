using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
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
internal sealed class GitHubTokens(GitHubConnectionStore store, ISecretStore secrets, ISecretVault vault, IEgressClient egress, IUserPrograms programs, Func<string, string?> find, TimeProvider time)
{
    /// <summary>The vault's name for the refresh token.</summary>
    public const string RefreshRef = "github-refresh";

    /// <summary>How long before its end an expiring access token is renewed.</summary>
    public static readonly TimeSpan Early = TimeSpan.FromMinutes(5);

    private readonly Lock _gate = new();
    private Task<bool>? _renewing;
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
                return Task.FromResult(true);
            }

            // One renewal at a time; a caller that comes while one runs waits for it and takes its outcome. The renewal itself is not
            // cancelled by any one caller, since the others wait for it; each caller stops waiting when its own token is cancelled.
            if (_renewing is not { IsCompleted: false })
            {
                _renewing = RenewOnceAsync();
            }

            renewing = _renewing;
        }

        return renewing.WaitAsync(cancellationToken);
    }

    private async Task<bool> RenewOnceAsync()
    {
        await Task.Yield();
        if (store.Connection is not { } connection || !await KeptAsync(connection, CancellationToken.None).ConfigureAwait(false))
        {
            return false;
        }

        bool renewed = connection.Way switch
        {
            GitHubWays.Device => await RefreshAsync(connection, CancellationToken.None).ConfigureAwait(false),
            GitHubWays.Cli => await RereadAsync(connection, CancellationToken.None).ConfigureAwait(false),
            _ => false,
        };
        if (renewed)
        {
            Interlocked.Increment(ref _generation);
        }

        return renewed;
    }

    /// <summary>Keeps <paramref name="access"/> and, for an expiring sign-in, <paramref name="refresh"/>; the refresh token first, so a pair is never half old.</summary>
    /// <returns>The start of the access token's digest, which the connection records.</returns>
    public async Task<string> KeepAsync(char[] access, char[]? refresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        if (refresh is not null)
        {
            using var held = new SecretValue(refresh);
            _ = await secrets.SetAsync(SecretNames.ProviderKind, RefreshRef, held, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _ = await secrets.DeleteAsync(SecretNames.ProviderKind, RefreshRef, cancellationToken).ConfigureAwait(false);
        }

        using (var value = new SecretValue(access))
        {
            _ = await secrets.SetAsync(SecretNames.ProviderKind, GitHubApi.SecretRef, value, cancellationToken).ConfigureAwait(false);
        }

        Interlocked.Increment(ref _generation);
        return Digest(access);
    }

    /// <summary>Deletes both tokens.</summary>
    public async Task ForgetAsync(CancellationToken cancellationToken)
    {
        _ = await secrets.DeleteAsync(SecretNames.ProviderKind, GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
        _ = await secrets.DeleteAsync(SecretNames.ProviderKind, RefreshRef, cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _generation);
    }

    /// <summary>Whether the vault's access token is the one AG1 Sharp kept, not one the owner pasted since.</summary>
    public async Task<bool> KeptAsync(GitHubConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using SecretValue? token = await vault.TryGetAsync(GitHubApi.SecretRef, cancellationToken).ConfigureAwait(false);
        return token is not null && (connection.TokenDigest is null || string.Equals(token.Use(static span => Digest(span)), connection.TokenDigest, StringComparison.Ordinal));
    }

    /// <summary>The start of a token's SHA-256, in hex: enough to tell two tokens apart, nothing to rebuild one from.</summary>
    public static string Digest(ReadOnlySpan<char> token)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(token.ToArray());
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    /// <summary>An ISO 8601 time, or null.</summary>
    public static DateTimeOffset? Parse(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset at) ? at : null;

    private async Task<bool> RefreshAsync(GitHubConnection connection, CancellationToken cancellationToken)
    {
        string? clientId = connection.ClientId ?? store.ClientId;
        if (clientId is null || Parse(connection.RefreshExpiresAt) is { } ends && ends <= time.GetUtcNow())
        {
            SignedOut(connection, clientId is null ? GitHubFailures.SignedOut : GitHubFailures.Ended);
            return false;
        }

        byte[]? form;
        using (SecretValue? refresh = await vault.TryGetAsync(RefreshRef, cancellationToken).ConfigureAwait(false))
        {
            form = refresh?.Use(span => Form(clientId, span));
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
            string digest = await KeepAsync(access, issued.Refresh, cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = time.GetUtcNow();
            store.Keep(connection with
            {
                Problem = null,
                TokenDigest = digest,
                AccessExpiresAt = issued.AccessSeconds is { } lasts ? Iso(now.AddSeconds(lasts)) : null,
                RefreshExpiresAt = issued.RefreshSeconds is { } stays ? Iso(now.AddSeconds(stays)) : connection.RefreshExpiresAt,
            });
            return true;
        }
        finally
        {
            issued.Clear();
        }
    }

    private async Task<bool> RereadAsync(GitHubConnection connection, CancellationToken cancellationToken)
    {
        if (find("gh.exe") is not { } gh || !WorkspaceId.TryParse(connection.CliWorkspace, out WorkspaceId workspace))
        {
            SignedOut(connection, GitHubFailures.SignedOut);
            return false;
        }

        char[]? token = await GitHubCliFlow.TokenAsync(programs, workspace, gh, cancellationToken).ConfigureAwait(false);
        if (token is null)
        {
            SignedOut(connection, GitHubFailures.SignedOut);
            return false;
        }

        try
        {
            string digest = Digest(token);
            if (string.Equals(digest, connection.TokenDigest, StringComparison.Ordinal))
            {
                // The CLI holds the very token GitHub refused: it is signed out as well.
                SignedOut(connection, GitHubFailures.SignedOut);
                return false;
            }

            _ = await KeepAsync(token, null, cancellationToken).ConfigureAwait(false);
            store.Keep(connection with { Problem = null, TokenDigest = digest });
            return true;
        }
        finally
        {
            Array.Clear(token);
        }
    }

    private void SignedOut(GitHubConnection connection, string why)
    {
        store.Keep(connection with { Problem = why });
        Changed?.Invoke(GitHubChanges.Connected);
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
