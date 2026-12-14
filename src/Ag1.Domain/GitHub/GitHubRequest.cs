namespace Ag1.Domain.GitHub;

/// <summary>
/// One request of the <c>github</c> tool to the REST API (P7.4 contract 8; plan revision 114, design notes C13), as
/// the Kernel made it from the call's arguments. The Host sends it to <c>https://api.github.com</c> and adds the headers and the token,
/// once its endpoint is on the Host's list and the owner's table allows its class.
/// </summary>
/// <param name="Method"><c>GET</c> for a read; <c>POST</c>, <c>PATCH</c> or <c>PUT</c> for a write.</param>
/// <param name="PathAndQuery">The path under the API's origin with its query, every segment encoded: it begins with <c>/repos/</c>.</param>
/// <param name="Accept">The media type asked for.</param>
/// <param name="Body">A write's JSON body; null for a read.</param>
/// <param name="Class">The class of the action the request belongs to (2026-12-03); <see cref="GitHubActionClass.Read"/> for a read.</param>
/// <param name="What">What it does in a few words, such as "comment on issue #12", for the record of what models did; null for none.</param>
/// <param name="Repository">
/// For a search (stage 2), whose path names no repository: the one repository, <c>owner/name</c>, its query is held to. Null otherwise.
/// </param>
public sealed record GitHubRequest(string Method, string PathAndQuery, string Accept, ReadOnlyMemory<byte>? Body = null, GitHubActionClass Class = GitHubActionClass.Read, string? What = null, string? Repository = null)
{
    /// <summary>The media type of the API's JSON.</summary>
    public const string Json = "application/vnd.github+json";

    /// <summary>The media type of a pull request's diff.</summary>
    public const string Diff = "application/vnd.github.diff";

    /// <summary>The media type of a file's raw content.</summary>
    public const string Raw = "application/vnd.github.raw+json";

    /// <summary>
    /// The one GraphQL request ever sent (stage 2): mark a pull request ready for review, which the REST API cannot do. Its only variable is
    /// the pull request's node id, read from the REST API by the Kernel; the Host refuses any other GraphQL body.
    /// </summary>
    public const string ReadyMutation = "mutation($id:ID!){markPullRequestReadyForReview(input:{pullRequestId:$id}){pullRequest{number isDraft}}}";

    /// <summary>Whether the request writes.</summary>
    public bool Writes => !string.Equals(Method, "GET", StringComparison.Ordinal);
}
