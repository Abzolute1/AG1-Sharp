namespace Ag1.Domain.GitHub;

/// <summary>What a push came to (GitHub stage 2): whether GitHub took it, in plain words, and what a chat row of it needs.</summary>
/// <param name="Done">Whether GitHub took the push.</param>
/// <param name="Sentence">What happened, or GitHub's reason in plain words with the next step.</param>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="Branch">The branch.</param>
/// <param name="Old">The commit the branch held on GitHub before; null when the branch was new.</param>
/// <param name="New">The commit it holds now, or would have.</param>
/// <param name="Link">The branch's page on GitHub.</param>
/// <param name="Commits">How many commits the push added, as far as the Host read them.</param>
public sealed record GitHubPushed(bool Done, string Sentence, string Repository, string Branch, string? Old, string New, string Link, int Commits);
