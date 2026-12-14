namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// New project (plan revision 150): where a project is made, whether its name can be a folder's, and making its folder. A name that
/// cannot be a folder's, a folder that is already there with something in it, a file in its place and a folder that cannot be made each
/// get one plain sentence; nothing is ever overwritten or deleted, and an empty folder already there is used as it is.
/// </summary>
public static class ProjectFolders
{
    /// <summary>The folder new projects are made in when the user has not chosen one: <c>AG1 Projects</c> in their Documents.</summary>
    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AG1 Projects");

    /// <summary>The longest name a project may have; Windows takes 255 characters for a folder's name, and the path must stay short enough.</summary>
    public const int LongestName = 100;

    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];

    /// <summary>The folder new projects are made in: <paramref name="chosen"/> when the user chose one, else <see cref="Default"/>.</summary>
    public static string Parent(string chosen) => string.IsNullOrWhiteSpace(chosen) ? Default : chosen.Trim();

    /// <summary>Why <paramref name="name"/> cannot be a folder's name, in one sentence; null when it can.</summary>
    public static string? NameProblem(string name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "Give the project a name.";
        }

        if (trimmed.Length > LongestName)
        {
            return "That name is too long; keep it under " + LongestName.ToString(System.Globalization.CultureInfo.InvariantCulture) + " characters.";
        }

        if (trimmed.Any(static letter => letter < ' ' || "<>:\"/\\|?*".Contains(letter, StringComparison.Ordinal)))
        {
            return "A folder name cannot hold < > : \" / \\ | ? or *.";
        }

        if (trimmed.EndsWith('.'))
        {
            return "A folder name cannot end with a dot.";
        }

        string stem = trimmed.Split('.')[0].TrimEnd();
        return Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase)
            ? "Windows keeps the name " + stem.ToUpperInvariant() + " for itself; choose another."
            : null;
    }

    /// <summary>The folder a project named <paramref name="name"/> gets in <paramref name="parent"/>.</summary>
    public static string Target(string parent, string name) => Path.Combine(FolderPaths.Normal(parent), (name ?? string.Empty).Trim());

    /// <summary>
    /// Why the project's folder <paramref name="target"/> cannot be used, in one sentence; null when it is not there yet or is there and
    /// empty. Reads the file system: call it off the window's thread.
    /// </summary>
    public static string? TargetProblem(string target)
    {
        try
        {
            if (File.Exists(target))
            {
                return "A file named " + Path.GetFileName(target) + " is already there; choose another name.";
            }

            return Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()
                ? "A folder named " + Path.GetFileName(target) + " is already there with files in it; choose another name, or use it with Use a folder on this PC."
                : null;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return "A folder named " + Path.GetFileName(target) + " is already there and cannot be read; choose another name.";
        }
    }

    /// <summary>
    /// Makes the project's folder <paramref name="target"/> and the folders above it that are missing; nothing that is there is changed.
    /// Null when it is there to use, else why not, in one sentence. Reads and writes the file system: call it off the window's thread.
    /// </summary>
    public static string? Make(string target)
    {
        if (TargetProblem(target) is { } problem)
        {
            return problem;
        }

        try
        {
            _ = Directory.CreateDirectory(target);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return "Windows did not let AG1 Sharp make that folder; choose another place for new projects in Settings, Folders and tools.";
        }
        catch (Exception unmade) when (unmade is IOException or ArgumentException or NotSupportedException)
        {
            return "That folder could not be made; check that its drive is there and has room, or choose another place for new projects.";
        }
    }
}
