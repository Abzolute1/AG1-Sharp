namespace Ag1.Domain.GitHub;

/// <summary>What a push would do, as the decision reads it: which branch, whether it is the repository's default branch, whether it is forced.</summary>
/// <param name="Branch">The branch pushed to, without <c>refs/heads/</c>.</param>
/// <param name="DefaultBranch">Whether it is the repository's default branch.</param>
/// <param name="Forced">Whether the push is forced (always with lease when it runs).</param>
public sealed record GitHubPush(string Branch, bool DefaultBranch, bool Forced);
