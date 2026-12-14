using System.Runtime.CompilerServices;
using Ag1.Host.GitHub;
using Ag1.Security.Windows.Launching;

namespace Ag1.Host;

/// <summary>
/// Where containers keep their data and find their programs; with GitHub connected (stage 2, the parts once they are wired), a
/// container's commits carry the account's name and no-reply address where the user's git names none, and a command run with full
/// rights keeps the owner's own GitHub sign-in only when the owner's switch says so.
/// </summary>
internal static class HostContainment
{
    /// <summary>The containment options of a Host with <paramref name="options"/>, reading GitHub's parts from <paramref name="gitHub"/>.</summary>
    public static ContainmentOptions Of(HostOptions options, StrongBox<GitHubParts?> gitHub) =>
        new(options.DataDirectory, ContainmentOptions.SystemSearchDirectories(), options.ProbePath, options.InstallDirectory)
        {
            Containers = options.Containers,
            TraverseFloor = options.TraverseFloor,
            GitIdentity = () => gitHub.Value?.Store.Connection?.CommitIdentity is { } identity ? new GitIdentity(identity.Name, identity.Email) : null,
            FullRightsGitHubSignIn = () => gitHub.Value?.Access.Policy.SwitchesOrDefault.FullRightsSignIn == true,
        };
}
