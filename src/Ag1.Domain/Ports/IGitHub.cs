using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// GitHub's REST API as a session's Kernel reaches it (P7.4 contract 8; plan revision 114, design notes C13), and git's
/// own exchange with github.com for pushes and fetches (GitHub stage 2). The Host holds the token and sends; the Kernel holds the
/// operation. A session has this port only while the vault holds the token.
/// </summary>
public interface IGitHub
{
    /// <summary>
    /// Sends <paramref name="request"/> for <paramref name="operationId"/> and returns the answer, whatever its status. A write is sent at
    /// most once for an operation; a read at most once for each path. A request outside the Host's list of endpoints, or one the owner's
    /// table refuses now, is refused before anything is sent.
    /// </summary>
    /// <exception cref="Errors.Ag1Exception">The egress refused or failed, the vault no longer holds the token, the request is a repeat, or it was refused.</exception>
    Task<GitHubResponse> SendAsync(OperationId operationId, GitHubRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The one decision (2026-12-03): may this session's model do <paramref name="question"/>'s class of action on its repository, and must
    /// the owner be asked first. The Host adds the model, the owner's table, the chat folder's repositories and what it knows of their
    /// visibility to the question's access level and taint (<see cref="GitHubDecision.Decide"/>). Asked before an operation is proposed;
    /// <see cref="SendAsync"/> asks the table again before anything is sent.
    /// </summary>
    GitHubVerdict Decide(GitHubQuestion question);

    /// <summary>The chat folder's GitHub repositories as they are now (stage 2): a clone made in the folder is its own at once.</summary>
    GitHubFolder Folder { get; }

    /// <summary>
    /// The default branch of <paramref name="repository"/> as GitHub names it (stage 2), read once a session and kept; null when it could not
    /// be read. A read: the table must let the model read the repository.
    /// </summary>
    Task<string?> DefaultBranchAsync(string repository, CancellationToken cancellationToken);

    /// <summary>
    /// Pushes (stage 2): reads what the branch holds on GitHub now and the default branch, asks the table again with those, refuses a
    /// deletion, a tag, a forced push the table does not allow and any push that is not proven to only add commits unless forced, and then
    /// sends one ref update, as a compare-and-swap against the value just read, with the pack. Sent at most once for an operation.
    /// </summary>
    /// <exception cref="Errors.Ag1Exception">Refused before anything was sent, or the egress failed.</exception>
    Task<GitHubPushed> PushAsync(OperationId operationId, GitHubPushOrder order, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches (stage 2): asks GitHub for the branches and the commits the folder lacks, and writes the pack into the session's write
    /// container's scratch folder. A read.
    /// </summary>
    /// <exception cref="Errors.Ag1Exception">Refused before anything was sent, the egress failed, or GitHub's answer was not a pack.</exception>
    Task<GitHubFetched> FetchAsync(OperationId operationId, GitHubFetchOrder order, CancellationToken cancellationToken);

    /// <summary>Makes <paramref name="repository"/> the chat folder's own when it has none (stage 2): a clone made in it.</summary>
    void Link(string repository);

    /// <summary>
    /// Waits inside the Host, at most <paramref name="most"/>, until every status and check run of <paramref name="commit"/> has finished
    /// (stage 2): it reads them again with conditional requests, which GitHub does not count against the hourly limit when nothing changed,
    /// at growing intervals. A read.
    /// </summary>
    /// <exception cref="Errors.Ag1Exception">Refused before anything was sent, or the egress failed.</exception>
    Task<GitHubChecksWait> WaitChecksAsync(OperationId operationId, string repository, string commit, TimeSpan most, CancellationToken cancellationToken);
}
