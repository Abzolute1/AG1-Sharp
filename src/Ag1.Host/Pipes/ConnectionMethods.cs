using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Control;
using Ag1.Host.GitHub;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.Pipes;

/// <summary>
/// The MCP catalog's methods and GitHub's (the owner's requests of 2026-12-03), routed together: both reach services on the owner's
/// behalf, may start a program with the owner's rights (an installer, the GitHub CLI) in the Host's own folder, and may open a folder
/// to sandboxes as a toolchain is opened, asked of the owner.
/// </summary>
internal sealed class ConnectionMethods(CatalogMethods catalog, GitHubOwnerMethods gitHub, ToolchainRequests toolchains)
{
    /// <summary>Whether <paramref name="method"/> is only an owner connection's to send.</summary>
    public static bool IsOwnerOnly(string method) =>
        McpCatalogMethods.OwnerOnly.Contains(method, StringComparer.Ordinal) || GitHubMethods.OwnerOnly.Contains(method, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="method"/> is one of these.</summary>
    public static bool Handles(string method) =>
        McpCatalogMethods.All.Contains(method, StringComparer.Ordinal) || GitHubMethods.All.Contains(method, StringComparer.Ordinal);

    /// <summary>Answers one method; <paramref name="home"/> is the Host's own folder, set up for <paramref name="from"/> when it is not yet.</summary>
    public Task<JsonElement> DispatchAsync(ClientConnection from, string method, JsonElement? body, Func<CancellationToken, Task<WorkspaceId>> home, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        return GitHubMethods.All.Contains(method, StringComparer.Ordinal)
            ? gitHub.DispatchAsync(method, body, home, cancellationToken)
            : catalog.DispatchAsync(from, method, body, home, (folder, stop) => toolchains.GrantAsync(from, folder, stop), cancellationToken);
    }
}
