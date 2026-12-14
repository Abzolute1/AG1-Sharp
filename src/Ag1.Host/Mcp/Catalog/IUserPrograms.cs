using Ag1.Domain.Ids;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Programs the Host starts for the owner with the owner's own rights (2026-12-03): a package's installer, Docker fetching an image,
/// the GitHub CLI signing in. Each is started through the containment launcher in the host-control tier T4: pinned, in a job with
/// limits, journaled, with the user's profile and search path and nothing of the Host's environment, so that no key reaches it.
/// </summary>
internal interface IUserPrograms
{
    /// <summary>
    /// Starts <paramref name="executable"/> (an absolute path) with <paramref name="arguments"/> and <paramref name="variables"/>, for
    /// <paramref name="workspace"/>, a granted folder the launch is recorded under; it ends at <paramref name="limit"/> at the latest.
    /// </summary>
    /// <exception cref="Ag1.Domain.Errors.Ag1Exception">The launch was refused.</exception>
    Task<IUserProgram> StartAsync(WorkspaceId workspace, string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? variables, TimeSpan limit, CancellationToken cancellationToken);
}
