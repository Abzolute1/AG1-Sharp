namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The places the composer's folder chooser judges a folder against (plan revision 150), each in every form it is known by
/// (<see cref="FolderPaths.Forms"/>). The Host refuses a grant of the first three kinds whatever the chooser says; the chooser only says
/// so first, in plain words, and asks once more before a folder of the fourth kind.
/// </summary>
/// <param name="Profile">The user's profile folder: no workspace may be it or hold it.</param>
/// <param name="System">Windows, Program Files and ProgramData: no workspace may be, hold or lie in one.</param>
/// <param name="Own">AG1 Sharp's own data folder and the folder it runs from: no workspace may be, hold or lie in one.</param>
/// <param name="Wide">The profile's own large folders, such as Documents and Desktop: allowed, after asking once more.</param>
public sealed record BroadPlaces(IReadOnlyList<string> Profile, IReadOnlyList<string> System, IReadOnlyList<string> Own, IReadOnlyList<string> Wide)
{
    /// <summary>The places of the current user on this PC, with <paramref name="dataDirectory"/> and <paramref name="installation"/> as AG1 Sharp's own.</summary>
    public static BroadPlaces ForCurrentUser(string dataDirectory, string installation)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] system =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        ];
        string[] wide =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            profile.Length > 0 ? Path.Combine(profile, "Downloads") : string.Empty,
            Environment.GetEnvironmentVariable("OneDrive") ?? string.Empty,
        ];
        return new BroadPlaces(
            FolderPaths.Forms(profile),
            [.. system.SelectMany(FolderPaths.Forms).Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. new[] { dataDirectory, installation }.SelectMany(FolderPaths.Forms).Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. wide.SelectMany(FolderPaths.Forms).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }
}
