namespace Ag1.Host.GitHub;

/// <summary>How GitHub was connected and what it last said of the token; never the token.</summary>
/// <param name="Way">One of <c>device</c>, <c>cli</c> or <c>token</c>.</param>
/// <param name="Login">The account's login; null until GitHub was asked.</param>
/// <param name="Name">The account's display name; null for none.</param>
/// <param name="Scopes">The token's scopes as GitHub reported them.</param>
/// <param name="TokenKind">The kind of token in words.</param>
/// <param name="ExpiresAt">When GitHub said the token expires (its <c>github-authentication-token-expiration</c>); null for never or not known.</param>
/// <param name="ConnectedAt">When it was connected, ISO 8601.</param>
/// <param name="CheckedAt">When GitHub was last asked, ISO 8601.</param>
/// <param name="Problem">What was wrong when GitHub was last asked; null for nothing.</param>
internal sealed record GitHubConnection(string Way, string? Login, string? Name, IReadOnlyList<string> Scopes, string? TokenKind, string? ExpiresAt, string? ConnectedAt, string? CheckedAt, string? Problem)
{
    /// <summary>For an expiring sign-in: when the access token stops working (eight hours), ISO 8601.</summary>
    public string? AccessExpiresAt { get; init; }

    /// <summary>For an expiring sign-in: when the refresh token stops working (six months), after which the owner connects again.</summary>
    public string? RefreshExpiresAt { get; init; }

    /// <summary>
    /// The start of the SHA-256 of the access token AG1 Sharp kept, in hex: renewing checks it first, so that a token the owner pasted
    /// since is never overwritten by a refresh or a fresh copy of the GitHub CLI's.
    /// </summary>
    public string? TokenDigest { get; init; }

    /// <summary>Identifies the refresh token saved with this access token. Older connections have only the access digest.</summary>
    public string? RefreshDigest { get; init; }

    /// <summary>For the GitHub CLI: the folder its sign-in was run for, where its token is read again; null when not known.</summary>
    public string? CliWorkspace { get; init; }

    /// <summary>The account's number, which its no-reply address begins with (GitHub stage 2); null until GitHub was asked.</summary>
    public long? UserId { get; init; }

    /// <summary>
    /// The name and email commits made in a container carry when the user's own git configuration gives none (GitHub stage 2): the
    /// account's name, else its login, and its no-reply address <c>ID+login@users.noreply.github.com</c>; null without both.
    /// </summary>
    public (string Name, string Email)? CommitIdentity => Login is { Length: > 0 } login && UserId is { } id
        ? (Name is { Length: > 0 } name ? name : login, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{id}+{login}@users.noreply.github.com"))
        : null;

    /// <summary>For the app: the client id the sign-in was made with, which renewing names.</summary>
    public string? ClientId { get; init; }

    /// <summary>When the owner must connect again: the refresh token's end for an expiring sign-in, otherwise the token's.</summary>
    public string? EndsAt => RefreshExpiresAt ?? ExpiresAt;
}
