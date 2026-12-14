using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Secrets;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// The Host's GitHub against a stand-in GitHub, a stand-in GitHub CLI, a vault in memory and a test clock (2026-12-03): every answer
/// canned, nothing reaches the network.
/// </summary>
internal sealed class GitHubRig : IDisposable
{
    /// <summary>The stand-in GitHub CLI's path.</summary>
    public const string Gh = @"C:\Program Files\GitHub CLI\gh.exe";

    /// <summary>The folder the GitHub CLI is started for.</summary>
    public static readonly WorkspaceId Home = WorkspaceId.Parse("wsp_01934d2e000070008000000000000001");

    private GitHubParts? _parts;

    /// <summary>A rig; with <paramref name="clientId"/> the product's app, with <paramref name="gh"/> an installed GitHub CLI.</summary>
    public GitHubRig(string? clientId = null, string? gh = null)
    {
        ClientId = clientId;
        GhPath = gh;
    }

    public TestFolder Folder { get; } = new();

    public MemorySecrets Secrets { get; } = new();

    public ScriptedWeb Web { get; } = new();

    public FakePrograms Programs { get; } = new();

    public FakeTimeProvider Time { get; } = TestClock.Create();

    public List<string> Changes { get; } = [];

    public string? ClientId { get; }

    public string? GhPath { get; }

    /// <summary>The Host's GitHub, made at first use.</summary>
    public GitHubParts Parts => _parts ??= new GitHubParts(Folder.Path, Web, Secrets, Secrets, Programs, name => string.Equals(name, "gh.exe", StringComparison.Ordinal) ? GhPath : null, Time, ClientId)
    {
        Changed = Changes.Add,
    };

    /// <summary>The API's address of a path.</summary>
    public static string Api(string pathAndQuery) => "https://api.github.com" + pathAndQuery;

    /// <summary>Requests sent to the API, in order, as <c>METHOD /path?query</c>.</summary>
    public IReadOnlyList<string> Sent => [.. Web.Requests.Where(static request => string.Equals(request.Uri.Host, "api.github.com", StringComparison.Ordinal)).Select(static request => request.Method + " " + request.Uri.PathAndQuery)];

    /// <summary>Requests sent to github.com's sign-in.</summary>
    public IReadOnlyList<string> SignIns => [.. Web.Requests.Where(static request => string.Equals(request.Uri.Host, "github.com", StringComparison.Ordinal)).Select(ScriptedWeb.BodyOf)];

    /// <summary>Puts <paramref name="token"/> in the vault as AG1 Sharp's copy, and the connection as made by <paramref name="way"/>.</summary>
    public async Task ConnectAsync(string way, string token, string? refresh = null, TimeSpan? accessLasts = null, TimeSpan? refreshLasts = null, string? problem = null)
    {
        using (var value = new SecretValue(token))
        {
            _ = await Secrets.SetAsync(SecretNames.ProviderKind, GitHubApi.SecretRef, value, CancellationToken.None);
        }

        if (refresh is not null)
        {
            using var held = new SecretValue(refresh);
            _ = await Secrets.SetAsync(SecretNames.ProviderKind, GitHubTokens.RefreshRef, held, CancellationToken.None);
        }

        DateTimeOffset now = Time.GetUtcNow();
        Parts.Store.Keep(new GitHubConnection(way, "octocat", null, [], null, null, Iso(now), Iso(now), problem)
        {
            TokenDigest = GitHubTokens.Digest(token),
            AccessExpiresAt = accessLasts is { } lasts ? Iso(now + lasts) : null,
            RefreshExpiresAt = refreshLasts is { } stays ? Iso(now + stays) : null,
            CliWorkspace = string.Equals(way, GitHubWays.Cli, StringComparison.Ordinal) ? Home.ToString() : null,
            ClientId = string.Equals(way, GitHubWays.Device, StringComparison.Ordinal) ? ClientId : null,
        });
    }

    /// <summary>The vault's access token now.</summary>
    public string? Token => Secrets.Values.GetValueOrDefault("provider/github");

    /// <summary>The vault's refresh token now.</summary>
    public string? Refresh => Secrets.Values.GetValueOrDefault("provider/" + GitHubTokens.RefreshRef);

    public void Dispose() => Folder.Dispose();

    private static string Iso(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);
}
