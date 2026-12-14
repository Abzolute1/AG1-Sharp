using Ag1.Domain.Ports;
using Ag1.Host.GitHub;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host;

/// <summary>What the MCP catalog and GitHub are composed with in a test; the installed Host is composed with none.</summary>
/// <param name="Egress">The registry and GitHub, in place of the network; the Host's own egress when null.</param>
/// <param name="Programs">The owner's programs (installers, the GitHub CLI), in place of real ones; the launcher's when null.</param>
/// <param name="Find">Where a program such as <c>gh.exe</c> is found; the owner's search path when null.</param>
/// <param name="Packages">The folder packages are installed into; beside the data directory when null.</param>
/// <param name="Metered">Whether the connection is metered; Windows' answer when null.</param>
/// <param name="GitHubClientId">AG1 Sharp's GitHub app's client id; null for a build without the app.</param>
internal sealed record ConnectComposition(IEgressClient? Egress = null, IUserPrograms? Programs = null, Func<string, string?>? Find = null, string? Packages = null, Func<bool>? Metered = null, string? GitHubClientId = GitHubApp.ClientId);
