namespace Ag1.Host.GitHub;

/// <summary>Who a token belongs to.</summary>
/// <param name="Accepted">Whether GitHub accepted it.</param>
/// <param name="Login">The account's login.</param>
/// <param name="Name">Its display name; null for none.</param>
/// <param name="Scopes">The token's scopes; empty for a fine-grained token.</param>
/// <param name="ExpiresAt">When it expires, as GitHub wrote it; null for never.</param>
/// <param name="Id">The account's number, which its no-reply address begins with; null when not known.</param>
internal sealed record GitHubWho(bool Accepted, string? Login, string? Name, IReadOnlyList<string> Scopes, string? ExpiresAt, long? Id = null);
