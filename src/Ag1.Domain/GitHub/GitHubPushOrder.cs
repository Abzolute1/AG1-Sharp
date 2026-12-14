namespace Ag1.Domain.GitHub;

/// <summary>
/// A push the Kernel asks the Host to make (GitHub stage 2): which branch of which repository, the commit it is to hold, whether it is
/// forced, the commits' own bytes (from which the Host reads their parents itself), and the bundle git made of them in the container. The
/// Host decides the ref update from these alone; the model writes no refspec and no address.
/// </summary>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="Branch">The branch on GitHub, without <c>refs/heads/</c>; the same name as the folder's branch.</param>
/// <param name="Commit">The commit the branch is to hold.</param>
/// <param name="Forced">Whether the model asked to force the push.</param>
/// <param name="Commits">Each commit the pack adds, as its name and its object's bytes, newest first; at most <see cref="GitCommits.MaxRead"/>.</param>
/// <param name="Pack">The bundle git made in the container; the Host reads the pack out of it, and refuses one that is not a bundle. Empty for none.</param>
public sealed record GitHubPushOrder(string Repository, string Branch, string Commit, bool Forced, IReadOnlyList<(string Id, ReadOnlyMemory<byte> Raw)> Commits, ReadOnlyMemory<byte> Pack);
