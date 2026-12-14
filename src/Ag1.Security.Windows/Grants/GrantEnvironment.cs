using Ag1.Security.Windows.Paths;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The places on this machine that a grant must stay clear of. Each is listed as it is named and, when that differs, as the
/// final path the file system resolves it to, so that a place reached through a junction or a short name is recognised by
/// ancestry all the same (audit 2026-12-02, C9).
/// </summary>
/// <param name="UserProfile">The user's profile directory, and its final path when that differs.</param>
/// <param name="SystemDirectories">The Windows, Program Files and ProgramData directories: no workspace may be, contain or lie in one.</param>
/// <param name="DataRoot">The AG1 Sharp data root.</param>
/// <param name="Installation">The directory the Host runs from, with the client and <c>contained\</c> (revision 19, D-P4-31).</param>
/// <param name="CredentialDirectories">Directories that hold keys and credentials, in the profile and in the browsers' data.</param>
/// <param name="GrantedRoots">The roots of every active workspace and toolchain grant.</param>
internal sealed record GrantEnvironment(
    IReadOnlyList<string> UserProfile,
    IReadOnlyList<string> SystemDirectories,
    string DataRoot,
    string Installation,
    IReadOnlyList<string> CredentialDirectories,
    IReadOnlyList<string> GrantedRoots)
{
    /// <summary>The credential directories under the profile (plan P2.4 contract 5, extended by audit 2026-12-02, C9).</summary>
    internal static readonly string[] ProfileCredentialDirectories =
    [
        ".ssh", ".aws", ".azure", ".kube", ".docker", ".gnupg", @".config\gh", @".config\gcloud", ".terraform.d",
        @"AppData\Roaming\Microsoft", @"AppData\Local\Microsoft\Credentials", @"AppData\Roaming\GitHub CLI", @"AppData\Roaming\gnupg",
        @"AppData\Roaming\gcloud", @"AppData\Local\Google\Chrome\User Data", @"AppData\Local\Microsoft\Edge\User Data",
        @"AppData\Local\BraveSoftware\Brave-Browser\User Data", @"AppData\Local\Vivaldi\User Data", @"AppData\Roaming\Mozilla\Firefox",
        @"AppData\Roaming\Opera Software",
    ];

    /// <summary>The credential files under the profile: no toolchain may contain one, whether it exists yet or not.</summary>
    internal static readonly string[] ProfileCredentialFiles =
    [
        @".cargo\credentials", @".cargo\credentials.toml", @"AppData\Roaming\NuGet\NuGet.Config", ".npmrc", ".yarnrc.yml", ".git-credentials",
        @".config\git\credentials", ".netrc", "_netrc", ".pypirc", ".pgpass", @"AppData\Roaming\postgresql\pgpass.conf", @".m2\settings.xml",
        @".m2\settings-security.xml", @".gradle\gradle.properties", @".docker\config.json",
    ];

    /// <summary>
    /// The Program Files directories, by name and final path. A workspace never lies in one; a toolchain may, read in place
    /// through the access every container already has there (audit 2026-12-02, T1), and never in <see cref="NeverToolchains"/>.
    /// </summary>
    public IReadOnlyList<string> ProgramFiles { get; init; } = [];

    /// <summary>The Windows and ProgramData directories, which no toolchain may be, contain or lie in.</summary>
    public IReadOnlyList<string> ClosedToToolchains { get; init; } = [];

    /// <summary>Directories under Program Files that are never a toolchain: the packaged apps of the Store (<c>WindowsApps</c>).</summary>
    public IReadOnlyList<string> NeverToolchains { get; init; } = [];

    /// <summary>The credential files no toolchain may contain (<see cref="ProfileCredentialFiles"/>), as full paths.</summary>
    public IReadOnlyList<string> CredentialFiles { get; init; } = [];

    /// <summary>The environment of the current user on this machine.</summary>
    public static GrantEnvironment ForCurrentUser(string dataRoot, string installation, IReadOnlyList<string> grantedRoots)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string[] programFiles = [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        string[] closed = [.. Places(windows), .. Places(programData)];
        string[] programFilePlaces = [.. programFiles.SelectMany(Places).Distinct(StringComparer.OrdinalIgnoreCase)];
        return new GrantEnvironment(
            Places(profile),
            [.. closed, .. programFilePlaces],
            dataRoot,
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(installation)),
            [.. ProfileCredentialDirectories.SelectMany(relative => Places(Path.Combine(profile, relative)))],
            grantedRoots)
        {
            ProgramFiles = programFilePlaces,
            ClosedToToolchains = closed,
            NeverToolchains = [.. programFilePlaces.Select(static root => Path.Combine(root, "WindowsApps"))],
            CredentialFiles = [.. ProfileCredentialFiles.SelectMany(relative => Places(Path.Combine(profile, relative)))],
        };
    }

    /// <summary>
    /// <paramref name="path"/> as named, without a trailing separator, and its final path when it exists and that differs. An
    /// empty path, which a folder this machine lacks is reported as, names no place.
    /// </summary>
    internal static string[] Places(string path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return [];
        }

        string named = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return NtFile.FinalPathFollowingLinks(named) is { } final && !string.Equals(final, named, StringComparison.OrdinalIgnoreCase)
            ? [named, Path.TrimEndingDirectorySeparator(final)]
            : [named];
    }
}
