namespace Ag1.Domain.GitHub;

/// <summary>
/// How far a model may reach a GitHub repository (the owner's request of 2026-12-03): not at all, to read it, or to read it and write
/// to it (comment, open a pull request). Ordered, so that the stricter of two is the smaller.
/// </summary>
public enum GitHubAccess
{
    /// <summary>No access: nothing is sent for the repository.</summary>
    None = 0,

    /// <summary>Read only: the repository, its issues, pull requests, checks and files.</summary>
    Read = 1,

    /// <summary>Read and write: also comment on issues and open pull requests.</summary>
    Write = 2,
}
