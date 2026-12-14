using Ag1.Domain.Policy;

namespace Ag1.Domain.GitHub;

/// <summary>
/// What a session asks before it does something on GitHub (the GitHub brief of 2026-12-03): may this model do this class of action on
/// this repository, and must the owner be asked first. The Host adds the session's model, the chat folder's repositories and what it knows
/// of their visibility (<see cref="Ports.IGitHub.Decide"/>).
/// </summary>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="Class">The class of the action; <see cref="GitHubActionClass.Push"/> for any push, the push's facts deciding which push it is.</param>
/// <param name="Mode">The session's access level.</param>
/// <param name="Tainted">Whether the session has read untrusted content (GitHub's, the web's, an MCP server's).</param>
/// <param name="Push">For a push: the branch, whether it is the default branch, whether it is forced; null otherwise.</param>
/// <param name="What">What the action does in a few words, such as "comment on issue #12", for the sentences a person reads; null for the class's own words.</param>
public sealed record GitHubQuestion(string Repository, GitHubActionClass Class, SessionMode Mode, bool Tainted, GitHubPush? Push = null, string? What = null)
{
    /// <summary>The class the action is in: a push to the default branch, or a forced one, is its own class.</summary>
    public GitHubActionClass EffectiveClass => Class switch
    {
        GitHubActionClass.Push or GitHubActionClass.PushDefault or GitHubActionClass.ForcePush when Push is { Forced: true } => GitHubActionClass.ForcePush,
        GitHubActionClass.Push or GitHubActionClass.PushDefault when Push is { DefaultBranch: true } => GitHubActionClass.PushDefault,
        _ => Class,
    };
}
