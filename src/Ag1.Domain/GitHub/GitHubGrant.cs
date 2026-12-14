namespace Ag1.Domain.GitHub;

/// <summary>What the owner's table gives one model on one repository: how far, after the caps, and the setting of each class of writes.</summary>
/// <param name="Access">Blocked, read only, or read and write, after the cap for the model's kind.</param>
/// <param name="Classes">The setting of each class of writes; they apply only under <see cref="GitHubAccess.Write"/>.</param>
public sealed record GitHubGrant(GitHubAccess Access, GitHubClasses Classes)
{
    /// <summary>What the grant does with <paramref name="actionClass"/>: a read runs under Read only or more, a write needs Read and write and its class's setting.</summary>
    public GitHubClassSetting Of(GitHubActionClass actionClass) => actionClass == GitHubActionClass.Read
        ? Access >= GitHubAccess.Read ? GitHubClassSetting.Allowed : GitHubClassSetting.Off
        : Access == GitHubAccess.Write ? Classes.Of(actionClass) : GitHubClassSetting.Off;
}
