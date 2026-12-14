namespace Ag1.Domain.GitHub;

/// <summary>
/// A class of things a model may do on GitHub (the owner's request of 2026-12-03, decision 3 of the orchestrator's GitHub brief): under
/// Read and write, each class but <see cref="Read"/> has its own setting (<see cref="GitHubClassSetting"/>). Deleting branches and tags,
/// creating repositories and gists, and anything about settings, secrets, keys, webhooks, collaborators and visibility are no class at all:
/// the Host never calls those endpoints. The numbers are stored nowhere; the file names classes by <see cref="GitHubClasses.Key"/>.
/// </summary>
public enum GitHubActionClass
{
    /// <summary>Reading a repository, its issues, pull requests, checks and files; allowed by Read only and by Read and write.</summary>
    Read = 0,

    /// <summary>Commenting on issues and pull requests, and opening issues.</summary>
    Comment,

    /// <summary>Opening pull requests and updating their title, description and draft state.</summary>
    PullRequest,

    /// <summary>Pushing to a branch other than the default branch, without force.</summary>
    Push,

    /// <summary>Merging and closing pull requests.</summary>
    Merge,

    /// <summary>Re-running workflow runs and starting workflows.</summary>
    Workflows,

    /// <summary>Pushing straight to the repository's default branch, without force.</summary>
    PushDefault,

    /// <summary>Force pushing, always with lease, never to the default branch.</summary>
    ForcePush,
}
