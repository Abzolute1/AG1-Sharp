using Ag1.Domain.Containment;
using Ag1.Domain.Errors;

namespace Ag1.Security.Windows.Launching;

/// <summary>Where the containment adapter keeps its data and where it looks for executables.</summary>
/// <param name="DataRoot">The AG1 Sharp data root; session scratch directories live under it.</param>
/// <param name="SearchDirectories">
/// The directories a bare executable name is resolved in, in order. Never the workspace and never the working
/// directory (design spec §7.8 step 1).
/// </param>
/// <param name="ProbeExecutable">The full path of <c>ag1s-probe.exe</c>, which verifies a new grant from inside a container.</param>
/// <param name="Installation">
/// The directory the Host runs from, which holds the client and <c>contained\</c>; no grant may be, contain or lie
/// inside it (design spec P2.4 contract 3 step 2, revision 19, row D-P4-31).
/// </param>
public sealed record ContainmentOptions(string DataRoot, IReadOnlyList<string> SearchDirectories, string ProbeExecutable, string Installation)
{
    /// <summary>
    /// The job limits of each tier where they are not the plan's (<see cref="ResourceCaps.DefaultFor"/>): the most a
    /// launch in that tier may hold, its tool host and every command it runs together (audit 2026-12-02, C6). A tier
    /// not named here has the plan's. The owner's setting for it comes later.
    /// </summary>
    public IReadOnlyDictionary<ContainmentTier, ResourceCaps>? TierCeilings { get; init; }

    /// <summary>
    /// The highest folder that may get a traverse entry (audit 2026-12-02, W), or null for none: then every folder above a
    /// grant that the user owns gets one. Tests set it to their own folder, so that a test never changes a folder of the user's
    /// that another test or a running Host needs; the installed Host leaves it null.
    /// </summary>
    public string? TraverseFloor { get; init; }

    /// <summary>
    /// Whether the launcher puts one deny entry for AG1's toolchain capability on the user's window station <c>WinSta0</c> and
    /// refuses every launch while it cannot read it back (audit 2026-12-02, C5). Off by default: it changes a system object of
    /// the user's session, which is the owner's decision to make. Contained processes run on a station of their own either way.
    /// </summary>
    public bool DenyUserStation { get; init; }

    /// <summary>
    /// Which containers a grant's processes run in (2026-12-03): the installed Host's are named by the granted folder
    /// (<see cref="FolderContainers"/>); tests lease theirs from a fixed pool, so that a test run starts no container that was
    /// never started before.
    /// </summary>
    public IContainerNames Containers { get; init; } = new FolderContainers(DataRoot);

    /// <summary>
    /// The identity a container's commits carry when the user's own git configuration names none (GitHub stage 2), asked at every launch:
    /// the connected GitHub account's, or null for none.
    /// </summary>
    public Func<GitIdentity?>? GitIdentity { get; init; }

    /// <summary>
    /// The owner's switch "Commands run with my full rights may use my own git and GitHub CLI sign-in" (GitHub stage 2), asked at every launch
    /// in T4: off (or null), such a command finds no GitHub sign-in (<see cref="UserTier.WithoutGitHub"/>).
    /// </summary>
    public Func<bool>? FullRightsGitHubSignIn { get; init; }

    /// <summary>The folder every session's scratch directories are under; the folders above it need a traverse entry while any grant is in force.</summary>
    public string SessionsDirectory => Path.Combine(DataRoot, "sessions");

    /// <summary>The ceiling of <paramref name="tier"/>: the configured one, or else the plan's.</summary>
    /// <exception cref="ContainmentException">A configured ceiling is not positive, or the tier is none of the four.</exception>
    public ResourceCaps CeilingFor(ContainmentTier tier)
    {
        if (TierCeilings is null || !TierCeilings.TryGetValue(tier, out ResourceCaps? configured))
        {
            return ResourceCaps.DefaultFor(tier);
        }

        return configured is { JobMemoryBytes: > 0, ActiveProcesses: > 0 }
            ? configured
            : throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"The configured limits of tier {tier}, {configured}, are not positive.");
    }

    /// <summary>The production layout: data under <c>%LOCALAPPDATA%\AG1Sharp</c>, executables from the system directories.</summary>
    public static ContainmentOptions ForCurrentUser(string probeExecutable, string installation) => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AG1Sharp"),
        SystemSearchDirectories(),
        probeExecutable,
        installation);

    /// <summary>
    /// System32, Windows PowerShell 5.1, and PowerShell 7 and Git for Windows when they are installed in their
    /// standard places (design spec §3.1).
    /// </summary>
    public static IReadOnlyList<string> SystemSearchDirectories()
    {
        string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var directories = new List<string> { system, Path.Combine(system, "WindowsPowerShell", "v1.0") };
        foreach (string optional in (string[])[Path.Combine(programFiles, "PowerShell", "7"), Path.Combine(programFiles, "Git", "cmd")])
        {
            if (Directory.Exists(optional))
            {
                directories.Add(optional);
            }
        }

        return directories;
    }
}
