namespace Ag1.Domain.GitHub;

/// <summary>
/// A fetch the Kernel asks the Host to make (GitHub stage 2): the Host asks GitHub for the branches' commits the folder lacks and writes
/// the pack into the session's write container's scratch folder, from where git in the container takes it in.
/// </summary>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="Branch">The one branch to fetch; null for every branch.</param>
/// <param name="Haves">Commits the folder holds already (its branches and its copies of GitHub's), so that GitHub leaves them out.</param>
/// <param name="Name">
/// The name the Kernel chose for the fetch's files, <c>ag1-fetch-</c> and 32 hex digits: <c>.pack</c> holds the pack, <c>.heads</c> GitHub's
/// branches. The Host creates both, never over a file that is there.
/// </param>
public sealed record GitHubFetchOrder(string Repository, string? Branch, IReadOnlyList<string> Haves, string Name);
