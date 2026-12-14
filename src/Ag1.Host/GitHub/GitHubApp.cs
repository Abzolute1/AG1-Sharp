namespace Ag1.Host.GitHub;

/// <summary>
/// AG1 Sharp's own GitHub App (registered by the owner on 2026-12-03): device flow on, expiring user tokens, no redirect, no webhook, no
/// client secret and no private key; repository permissions Actions, Contents, Issues and Pull requests read and write, Checks, Commit
/// statuses and Metadata read only, and nothing else. The client id is an identifier, not a secret; <c>github.json</c> can name another
/// app's. The slug is kept here alone: where GitHub's API gives a page, that page is used instead.
/// </summary>
internal static class GitHubApp
{
    /// <summary>The client id this build connects with unless <c>github.json</c> names another.</summary>
    public const string ClientId = "Iv23liCBfN0oGaDcE8E0";

    /// <summary>The app's name on github.com, for its pages.</summary>
    public const string Slug = "ag1-sharp";

    /// <summary>GitHub's origin for pages and sign-in.</summary>
    public const string Web = "https://github.com";

    /// <summary>The page where the app is installed on an account and given repositories.</summary>
    public static string InstallPage(string? slug = null) => $"{Web}/apps/{slug ?? Slug}/installations/new";

    /// <summary>The page where the owner removes the app from accounts it is installed on.</summary>
    public const string InstallationsPage = Web + "/settings/installations";

    /// <summary>The page where the owner revokes apps they authorised to act for them.</summary>
    public const string AuthorizedAppsPage = Web + "/settings/apps/authorizations";

    /// <summary>The page where the owner revokes OAuth apps such as the GitHub CLI.</summary>
    public const string OAuthAppsPage = Web + "/settings/applications";

    /// <summary>The page where the owner manages fine-grained tokens.</summary>
    public const string TokensPage = Web + "/settings/personal-access-tokens";
}
