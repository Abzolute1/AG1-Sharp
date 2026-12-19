using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Control;
using Ag1.Host.Egress;
using Ag1.Host.Events;
using Ag1.Host.GitHub;
using Ag1.Host.Mcp;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Pipes;
using Ag1.Host.Providers;
using Ag1.Journal;

namespace Ag1.Host;

/// <summary>
/// How the MCP catalog and the GitHub connection are composed into the Host (the owner's requests of 2026-12-03): one egress for the
/// registry and GitHub (the Host's own, or a test's), one way to start the owner's programs (the launcher's host-control tier), the
/// catalog's files and the GitHub files in the data directory, and packages installed beside it in <c>&lt;data&gt;-mcp</c>, a folder of
/// AG1 Sharp's own that sandboxes may be opened to.
/// </summary>
internal static class ConnectionWiring
{
    /// <summary>The folder packages are installed into, beside the data directory.</summary>
    public static string PackagesOf(string dataDirectory) => dataDirectory.TrimEnd('\\', '/') + "-mcp";

    /// <summary>The catalog's and GitHub's methods, with the Host's GitHub every session's GitHub shares.</summary>
    public static (ConnectionMethods Methods, GitHubParts GitHub) Build(
        HostOptions options, CatalogPending pending, ConnectComposition? composition, IEgressClient hostEgress, ISecretStore secrets, ISecretVault vault, IContainmentLauncher launcher, IWorkspaceGrantStore grants, HostControl control, JournalReader reader, IIdSource ids, McpCatalog mcp, EventHub hub, TimeProvider time, Web.SiteIcons? sites = null, Func<string>? iconChoice = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(mcp);
        IEgressClient egress = composition?.Egress ?? hostEgress;
        IUserPrograms programs = composition?.Programs ?? new UserPrograms(launcher, ids);
        Func<string, string?> find = composition?.Find ?? PackageRuntimes.Find;
        Func<IReadOnlyList<string>>? nodes = composition is null ? PackageRuntimes.FindNodePaths : null;
        string packages = composition?.Packages ?? PackagesOf(options.DataDirectory);
        var links = new CatalogLinks(options.DataDirectory);
        var store = new CatalogStore(options.DataDirectory, time);
        var refresher = new CatalogRefresher(egress, store, time, options.Offline, composition?.Metered ?? Security.Windows.Network.MeteredConnection.IsMetered);
        Func<string> choice = iconChoice ?? (static () => WebIconSources.Site);
        var icons = new CatalogIcons(egress, options.DataDirectory, time, options.Offline, choice, async (host, token) =>
            sites is not null && (await sites.ReadAsync(host, token).ConfigureAwait(false)).Icon is { } icon ? Convert.FromBase64String(icon) : null);
        mcp.Registry.IsOff = links.IsOff;
        var catalog = new CatalogMethods(
            store,
            refresher,
            links,
            new CatalogAdder(secrets, new PackageInstaller(programs), pending),
            new McpMethods(new McpRequests(control, reader), reader, mcp, pending),
            mcp,
            async token => PackageRuntimes.Facts(packages, await grants.ListToolchainsAsync(token).ConfigureAwait(false), find, nodes),
            icons,
            time)
        {
            Changed = hub.OnCatalogChanged,
        };
        refresher.Progress = catalog.OnProgress;
        mcp.Describe = catalog.Describe;
        mcp.Removed = links.Forget;
        var gitHub = new GitHubParts(options.DataDirectory, egress, secrets, vault, programs, find, time, composition is null ? GitHubApp.ClientId : composition.GitHubClientId) { Changed = hub.OnGitHubChanged };
        catalog.Note = id => GitHubMcpNote(id, gitHub.Store.Connection is { Login: not null });
        return (new ConnectionMethods(catalog, gitHub.Methods, new ToolchainRequests(control, grants, reader, ids)), gitHub);
    }

    /// <summary>The sentence the review of GitHub's own MCP server adds while GitHub is connected (GitHub stage 2); null otherwise.</summary>
    public static string? GitHubMcpNote(string id, bool connected) =>
        connected && (string.Equals(id, "io.github.github/github-mcp-server", StringComparison.OrdinalIgnoreCase) || id.EndsWith("/github-mcp-server", StringComparison.OrdinalIgnoreCase))
            ? "GitHub is connected already, so models reach your repositories through the github tool under your rules in Settings, GitHub; this server would be a second way in, with its own sign-in and without those rules."
            : null;

    /// <summary>The model <paramref name="session"/> talks to now, as the access table names models; null when it has none.</summary>
    public static GitHubModel? ModelOf(ModelCatalog models, SessionId session)
    {
        ArgumentNullException.ThrowIfNull(models);
        return models.For(session).Profile is { } profile ? new GitHubModel(profile.Id, profile.Model, profile.SelfHosted) : null;
    }

    /// <summary>
    /// The Host's egress for providers (P5.4 contract 3; plan revision 68, C2): the installed Host's with the system's
    /// resolver, the provider connector, the install's vault (C35), and no fixture; a test's with the seams it gives. The vault is the
    /// staging one over the install's, or over a test's (provider setup of 2026-12-03).
    /// </summary>
    public static ProviderEgress ProviderEgressOf(HostOptions options, ProviderComposition? providers, ISecretVault vault, TimeProvider time, Func<string, bool, bool> owned, ProviderPool pool) => new(
        providers?.Resolver ?? new SystemResolver(),
        providers?.Connector ?? new ProviderConnector(),
        vault,
        Redactor.Shared,
        time,
        options.Offline,
        providers?.Fixtures ?? [],
        owned,
        pool);
}
