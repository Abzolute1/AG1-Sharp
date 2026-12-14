namespace Ag1.Domain.GitHub;

/// <summary>
/// The GitHub repositories the chat's folder belongs to, read from its git remotes: its own (<c>origin</c>, or the only one) and any other
/// it names, such as the <c>upstream</c> of a fork. The guard after untrusted content reads it (decision 4 of the GitHub brief).
/// </summary>
/// <param name="Own">The folder's own repository, <c>owner/name</c>; null when the folder has none on GitHub, or no folder.</param>
/// <param name="Others">The folder's other GitHub repositories.</param>
/// <param name="OwnPrivate">Whether its own repository is private; null when not known.</param>
public sealed record GitHubFolder(string? Own, IReadOnlyList<string> Others, bool? OwnPrivate = null)
{
    /// <summary>A chat without a folder on GitHub.</summary>
    public static GitHubFolder None { get; } = new(null, []);

    /// <summary>Whether <paramref name="repository"/> is the folder's own.</summary>
    public bool IsOwn(string repository) => Own is not null && string.Equals(Own, repository, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="repository"/> is one of the folder's repositories.</summary>
    public bool Contains(string repository) => IsOwn(repository) || Others.Contains(repository, StringComparer.OrdinalIgnoreCase);
}
