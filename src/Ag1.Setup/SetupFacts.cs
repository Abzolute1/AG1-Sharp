using System.Globalization;
using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>
/// What the welcome says before anything is done, read from the machine and the release beside the program: the version, how many files
/// and how much room, where they go, whether an earlier installation is there, and what would stop an install. Nothing here writes.
/// </summary>
/// <param name="Version">The version this release installs.</param>
/// <param name="Layout">Where the installation, its shortcut and the user's data live.</param>
/// <param name="PayloadDirectory">The release being installed.</param>
/// <param name="OsBuild">Windows' build number.</param>
/// <param name="Files">The release's files, its manifest among them.</param>
/// <param name="Bytes">Their size.</param>
/// <param name="Needed">The room an install needs on the installation's drive: the release, less what an earlier installation already takes.</param>
/// <param name="FreeBytes">The room free on that drive, when Windows says.</param>
/// <param name="Existing">Whether an earlier installation is there: its folder or its entry in Settings, Apps.</param>
/// <param name="Blocker">Why an install cannot start, in words; null when it can.</param>
/// <param name="Running">The AG1 programs running from the installation, which must be closed first; empty when none is.</param>
internal sealed record SetupFacts(
    string Version,
    SetupLayout Layout,
    string PayloadDirectory,
    int OsBuild,
    int Files,
    long Bytes,
    long Needed,
    long? FreeBytes,
    bool Existing,
    string? Blocker,
    IReadOnlyList<string> Running)
{
    /// <summary>Whether an install may start now: nothing blocks it and no AG1 program runs from the installation.</summary>
    public bool Ready => Blocker is null && Running.Count == 0;

    /// <summary>Reads the facts of <paramref name="machine"/>; <paramref name="freeSpace"/> answers the room free on the drive of a path.</summary>
    public static SetupFacts Read(ISetupMachine machine, string version, Func<string, long?> freeSpace)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(freeSpace);
        SetupLayout layout = SetupLayout.For(machine);
        string payload = Path.GetFullPath(machine.PayloadDirectory);
        (int files, long bytes) = Measure(payload);
        bool existing = Directory.Exists(layout.InstallDirectory) || machine.UninstallEntryExists();
        long already = Directory.Exists(layout.InstallDirectory) ? Measure(layout.InstallDirectory).Bytes : 0;
        long needed = Math.Max(0, bytes - already);
        long? free = freeSpace(layout.InstallDirectory);
        string? blocker = null;
        if (machine.OsBuild < SetupLayout.MinimumOsBuild)
        {
            blocker = string.Create(CultureInfo.InvariantCulture, $"AG1 Sharp needs Windows 11 version 23H2 (build {SetupLayout.MinimumOsBuild}) or later. This PC has build {machine.OsBuild}.");
        }
        else if (string.Equals(Path.TrimEndingDirectorySeparator(payload), Path.TrimEndingDirectorySeparator(Path.GetFullPath(layout.InstallDirectory)), StringComparison.OrdinalIgnoreCase))
        {
            blocker = "This is the installed copy of AG1 Sharp. Run setup from the folder you extracted the release to.";
        }
        else if (free is { } room && room < needed)
        {
            blocker = $"There is not enough room on {Drive(layout.InstallDirectory)}: setup needs {Size(needed)} and {Size(room)} is free.";
        }

        return new SetupFacts(version, layout, payload, machine.OsBuild, files, bytes, needed, free, existing, blocker, machine.RunningFrom(layout.InstallDirectory));
    }

    /// <summary>The room free on the drive of <paramref name="path"/>, as Windows reports it; null when it cannot say.</summary>
    public static long? DriveFreeSpace(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A size in words: <c>820 KB</c>, <c>312 MB</c>, <c>1.4 GB</c>.</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 1024L * 1024 => string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (bytes + 1023) / 1024)} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{(bytes + (1024 * 1024) - 1) / (1024 * 1024)} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.0} GB"),
    };

    /// <summary>The drive a path is on, as Explorer names it: <c>C:</c>.</summary>
    public static string Drive(string path) => Path.GetPathRoot(Path.GetFullPath(path))?.TrimEnd('\\') ?? path;

    private static (int Files, long Bytes) Measure(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return (0, 0);
        }

        int files = 0;
        long bytes = 0;
        foreach (FileInfo file in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            files++;
            bytes += file.Length;
        }

        return (files, bytes);
    }
}
