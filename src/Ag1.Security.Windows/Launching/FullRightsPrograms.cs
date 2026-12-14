using Ag1.Domain.Containment;
using Ag1.Domain.Ports;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// Whether a program a contained command could not find is found where a run with the user's full rights looks (2026-12-11): the
/// search directories and granted toolchains, then the user's own <c>PATH</c>, as <see cref="UserTier"/> gives that run, with the
/// user's <c>PATHEXT</c>. The tool host in the sandbox cannot see the user's folders, so the Host looks before the Kernel offers a
/// rerun: a 171-minute run sent <c>| tail -40</c>, <c>| head -50</c> and <c>grep</c> outside the sandbox, where they failed the same way.
/// </summary>
public static class FullRightsPrograms
{
    /// <summary>The extensions Windows tries when the user's environment names none.</summary>
    private const string DefaultExtensions = ".COM;.EXE;.BAT;.CMD";

    /// <summary>The longest name looked for; a longer one is no program name.</summary>
    private const int MaxName = 260;

    /// <summary>The folders a launch resolves a bare name in, before the user's own <c>PATH</c>: the options', then the granted toolchains'.</summary>
    public static IReadOnlyList<string> SearchDirectories(ContainmentOptions options, IReadOnlyList<ToolchainGrant> toolchains)
    {
        ArgumentNullException.ThrowIfNull(options);
        return [.. options.SearchDirectories.Concat(Grants.ToolchainLayout.SearchDirectories(toolchains)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether the run with full rights would find <paramref name="name"/>, with the Host's environment as the user's.</summary>
    public static async ValueTask<bool> FindsAsync(string name, ContainmentOptions options, IContainmentJournal journal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(journal);
        IReadOnlyList<ToolchainGrant> toolchains = await journal.ActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
        string path = UserTier.PathOf(SearchDirectories(options, toolchains), Environment.GetEnvironmentVariable("PATH"));
        return Finds(name, path, Environment.GetEnvironmentVariable("PATHEXT"), File.Exists, FixedDrive);
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a program in a folder of <paramref name="path"/>: a file whose extension is one of
    /// <paramref name="extensions"/>, named with it or without. The name comes from what a contained command printed, so it may be
    /// anything (review of 2026-12-11): it is looked for only in the folders of the PATH, never elsewhere, or whether a rerun is
    /// offered would tell whether any file of the user's exists. A full path counts only when, normalised, its folder is a folder
    /// of the PATH; a relative one is the workspace's, which the sandbox already reads. No file is asked about that is not on a
    /// local fixed drive (<paramref name="fixedDrive"/> of its <c>X:\</c> root), so a UNC or device path, or a PATH folder on a
    /// share, touches no network.
    /// </summary>
    internal static bool Finds(string name, string path, string? extensions, Func<string, bool> exists, Func<string, bool> fixedDrive)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxName || name is "." or ".." || name.AsSpan().IndexOfAny(Path.GetInvalidPathChars()) >= 0
            || name.Contains('*', StringComparison.Ordinal) || name.Contains('?', StringComparison.Ordinal))
        {
            return false;
        }

        string[] tried = [.. (string.IsNullOrWhiteSpace(extensions) ? DefaultExtensions : extensions).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        string[] folders = [.. path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Local).OfType<string>().Where(fixedDrive).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (name.Contains('\\', StringComparison.Ordinal) || name.Contains('/', StringComparison.Ordinal) || name.Contains(':', StringComparison.Ordinal))
        {
            return Local(name) is { } full && Path.GetDirectoryName(full) is { } folder
                && folders.Contains(folder, StringComparer.OrdinalIgnoreCase)
                && Candidates(full, tried).Any(exists);
        }

        return folders.Any(folder => Candidates(Path.Combine(folder, name), tried).Any(exists));
    }

    /// <summary>
    /// <paramref name="path"/> normalised, without a trailing separator, when it is a full path rooted at a drive letter
    /// (<c>X:\…</c>); null for anything else, a relative path, a UNC path (<c>\\server\share</c>) or a device path (<c>\\?\</c>,
    /// <c>\\.\</c>). Decided on the text alone: nothing is asked of the file system.
    /// </summary>
    private static string? Local(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
        {
            return null;
        }

        // A path that starts with a drive letter, a colon and a separator stays one when normalised; ".." stops at the drive's root.
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>Whether the drive of <paramref name="folder"/> (<c>X:\</c>) is a local fixed one; asks the drive's type, not the network.</summary>
    private static bool FixedDrive(string folder) => new DriveInfo(folder[..3]).DriveType == DriveType.Fixed;

    /// <summary>The file named with an extension of <paramref name="extensions"/>, then the file with each of them appended.</summary>
    private static IEnumerable<string> Candidates(string file, string[] extensions)
    {
        IEnumerable<string> itself = extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) ? [file] : [];
        return itself.Concat(extensions.Select(extension => file + extension));
    }
}
