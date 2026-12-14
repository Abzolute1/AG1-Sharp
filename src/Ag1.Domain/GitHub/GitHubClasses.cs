namespace Ag1.Domain.GitHub;

/// <summary>
/// The setting of each class of GitHub writes under Read and write (decision 3 of the GitHub brief of 2026-12-03). A new connection, and a
/// rule that names none, has <see cref="Defaults"/>: comments, pull requests and pushes to the model's own branches allowed; merging and
/// workflows asked first; pushing to the default branch and force pushing off.
/// </summary>
/// <param name="Comment">Commenting and opening issues.</param>
/// <param name="PullRequest">Opening and updating pull requests.</param>
/// <param name="Push">Pushing to its own branches.</param>
/// <param name="Merge">Merging and closing pull requests.</param>
/// <param name="Workflows">Re-running and starting workflows.</param>
/// <param name="PushDefault">Pushing straight to the default branch.</param>
/// <param name="ForcePush">Force pushing, with lease, never to the default branch.</param>
public sealed record GitHubClasses(
    GitHubClassSetting Comment,
    GitHubClassSetting PullRequest,
    GitHubClassSetting Push,
    GitHubClassSetting Merge,
    GitHubClassSetting Workflows,
    GitHubClassSetting PushDefault,
    GitHubClassSetting ForcePush)
{
    /// <summary>The settings of a new connection and of a rule that names none.</summary>
    public static GitHubClasses Defaults { get; } = new(
        GitHubClassSetting.Allowed,
        GitHubClassSetting.Allowed,
        GitHubClassSetting.Allowed,
        GitHubClassSetting.Ask,
        GitHubClassSetting.Ask,
        GitHubClassSetting.Off,
        GitHubClassSetting.Off);

    /// <summary>Every class that has a setting, in the order they are shown: every class but <see cref="GitHubActionClass.Read"/>.</summary>
    public static IReadOnlyList<GitHubActionClass> Writes { get; } =
    [
        GitHubActionClass.Comment,
        GitHubActionClass.PullRequest,
        GitHubActionClass.Push,
        GitHubActionClass.Merge,
        GitHubActionClass.Workflows,
        GitHubActionClass.PushDefault,
        GitHubActionClass.ForcePush,
    ];

    /// <summary>The setting of <paramref name="actionClass"/>; <see cref="GitHubClassSetting.Allowed"/> for a read, which has none.</summary>
    public GitHubClassSetting Of(GitHubActionClass actionClass) => actionClass switch
    {
        GitHubActionClass.Comment => Comment,
        GitHubActionClass.PullRequest => PullRequest,
        GitHubActionClass.Push => Push,
        GitHubActionClass.Merge => Merge,
        GitHubActionClass.Workflows => Workflows,
        GitHubActionClass.PushDefault => PushDefault,
        GitHubActionClass.ForcePush => ForcePush,
        GitHubActionClass.Read => GitHubClassSetting.Allowed,
        _ => GitHubClassSetting.Off,
    };

    /// <summary>These settings with <paramref name="actionClass"/> set to <paramref name="setting"/>; a read has no setting and is ignored.</summary>
    public GitHubClasses With(GitHubActionClass actionClass, GitHubClassSetting setting) => actionClass switch
    {
        GitHubActionClass.Comment => this with { Comment = setting },
        GitHubActionClass.PullRequest => this with { PullRequest = setting },
        GitHubActionClass.Push => this with { Push = setting },
        GitHubActionClass.Merge => this with { Merge = setting },
        GitHubActionClass.Workflows => this with { Workflows = setting },
        GitHubActionClass.PushDefault => this with { PushDefault = setting },
        GitHubActionClass.ForcePush => this with { ForcePush = setting },
        _ => this,
    };

    /// <summary>The stricter of these and <paramref name="other"/>, class by class.</summary>
    public GitHubClasses Stricter(GitHubClasses other)
    {
        ArgumentNullException.ThrowIfNull(other);
        GitHubClasses result = this;
        foreach (GitHubActionClass actionClass in Writes)
        {
            if (other.Of(actionClass) < result.Of(actionClass))
            {
                result = result.With(actionClass, other.Of(actionClass));
            }
        }

        return result;
    }

    /// <summary>Whether every setting is one of the three.</summary>
    public bool IsValid() => Writes.All(actionClass => Enum.IsDefined(Of(actionClass)));

    /// <summary>The word a file and a method name <paramref name="actionClass"/> by, such as <c>pullRequest</c>.</summary>
    public static string Key(GitHubActionClass actionClass) => actionClass switch
    {
        GitHubActionClass.Read => "read",
        GitHubActionClass.Comment => "comment",
        GitHubActionClass.PullRequest => "pullRequest",
        GitHubActionClass.Push => "push",
        GitHubActionClass.Merge => "merge",
        GitHubActionClass.Workflows => "workflows",
        GitHubActionClass.PushDefault => "pushDefault",
        _ => "forcePush",
    };

    /// <summary>The class a word names, or null when it names none.</summary>
    public static GitHubActionClass? ClassOf(string? key) =>
        key is null ? null : Writes.Prepend(GitHubActionClass.Read).Cast<GitHubActionClass?>().FirstOrDefault(actionClass => string.Equals(Key(actionClass!.Value), key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The word a file and a method name <paramref name="setting"/> by: <c>off</c>, <c>ask</c> or <c>allowed</c>.</summary>
    public static string Word(GitHubClassSetting setting) => setting switch
    {
        GitHubClassSetting.Allowed => "allowed",
        GitHubClassSetting.Ask => "ask",
        _ => "off",
    };

    /// <summary>The setting a word names, or null when it names none.</summary>
    public static GitHubClassSetting? SettingOf(string? word) => word?.ToUpperInvariant() switch
    {
        "ALLOWED" => GitHubClassSetting.Allowed,
        "ASK" => GitHubClassSetting.Ask,
        "OFF" => GitHubClassSetting.Off,
        _ => null,
    };
}
