namespace Ag1.Domain.GitHub;

/// <summary>
/// The most the models on this PC, and the cloud models, may do on GitHub, in any repository (decision 6 of the GitHub brief of
/// 2026-12-03): "Never more than this", and exactly that. A rule, however exactly it names a repository or a model, can lower what a cap
/// allows and never raise it. <see cref="GitHubAccess.Write"/> is no cap at all.
/// </summary>
/// <param name="Local">The most a model that runs on this PC or the owner's own network may do.</param>
/// <param name="Cloud">The most a model a provider runs may do.</param>
public sealed record GitHubModelCaps(GitHubAccess Local, GitHubAccess Cloud)
{
    /// <summary>No cap for either kind of model.</summary>
    public static GitHubModelCaps None { get; } = new(GitHubAccess.Write, GitHubAccess.Write);

    /// <summary>The cap for <paramref name="model"/>; for a session whose model is not known, the stricter of the two.</summary>
    public GitHubAccess For(GitHubModel? model) => model is null ? (GitHubAccess)Math.Min((int)Local, (int)Cloud) : model.Local ? Local : Cloud;
}
