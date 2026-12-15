using System.Globalization;
using System.IO.Compression;

namespace Ag1.Setup.Bundle;

/// <summary>
/// Unpacks the carried release into a folder, closed to anything that would write outside it: an entry whose name is rooted (a drive, a
/// share, a leading slash) or names a stream, or whose full path leaves the folder ("..\"), stops the unpacking; so does a name given
/// twice, more entries or more bytes than a release can have, or a damaged zip. On any failure what was unpacked is deleted again.
/// </summary>
internal static class BundleExtractor
{
    /// <summary>The most entries a release zip may have (setup's manifest allows 4,096 files).</summary>
    public const int MaxEntries = 8_192;

    /// <summary>The most bytes the unpacked release may take: 8 GiB, far above a release.</summary>
    public const long MaxBytes = 8L << 30;

    /// <summary>
    /// Unpacks <paramref name="zip"/> into <paramref name="destination"/>, which must not exist or be an empty folder; answers the number of
    /// files written. On any failure nothing it wrote is left: the folder is deleted (or, when it existed before, emptied) and the error
    /// is thrown on.
    /// </summary>
    public static int ExtractToNew(Stream zip, string destination)
    {
        ArgumentNullException.ThrowIfNull(zip);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        bool existed = Directory.Exists(root);
        if (existed && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new IOException($"{root} is not empty; the release is unpacked only into a new or empty folder.");
        }

        if (File.Exists(root))
        {
            throw new IOException($"{root} is a file; the release is unpacked only into a new or empty folder.");
        }

        Directory.CreateDirectory(root);
        try
        {
            return Extract(zip, root);
        }
        catch
        {
            Remove(root, keepFolder: existed);
            throw;
        }
    }

    /// <summary>Deletes <paramref name="folder"/> and everything in it; with <paramref name="keepFolder"/> only what is in it. False when it could not.</summary>
    public static bool Remove(string folder, bool keepFolder = false)
    {
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            if (!Directory.Exists(folder))
            {
                return true;
            }

            if (!keepFolder)
            {
                // A link inside is removed as a link; .NET's recursive delete does not follow reparse points.
                Directory.Delete(folder, recursive: true);
                return true;
            }

            foreach (string entry in Directory.EnumerateFileSystemEntries(folder).ToList())
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The full path an entry named <paramref name="name"/> is written to under <paramref name="root"/> (a full path without a trailing
    /// separator), or an <see cref="InvalidDataException"/> naming why it is refused.
    /// </summary>
    public static string TargetOf(string root, string name)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(name);
        string relative = name.Replace('/', '\\');
        if (relative.Length == 0 || relative.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The release has an entry with an empty or invalid name ('{name}').");
        }

        // A rooted name (C:\, C:x, \x, \\server\share) or one with a colon (a drive, or an alternate data stream) is never written.
        if (Path.IsPathRooted(relative) || relative.Contains(':', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The release's entry '{name}' names an absolute or rooted path; nothing is unpacked from it.");
        }

        // The path is built a name at a time, each one a plain file name: no "." or "..", no empty part. Then, as a second check, the
        // whole path must still be under root.
        string target = root;
        foreach (string part in relative.Split('\\'))
        {
            if (part.Length == 0 || part is "." or ".." || !string.Equals(Path.GetFileName(part), part, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"The release's entry '{name}' would be written outside the folder it is unpacked into, or names a part '.', '..' or ''; nothing is unpacked from it.");
            }

            target = Path.Combine(target, Path.GetFileName(part));
        }

        target = Path.GetFullPath(target);
        if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The release's entry '{name}' would be written outside the folder it is unpacked into; nothing is unpacked from it.");
        }

        return target;
    }

    private static int Extract(Stream zip, string root)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The release has {archive.Entries.Count} entries, more than the {MaxEntries} a release may have."));
        }

        long total = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            total += entry.Length;
            if (entry.Length < 0 || total > MaxBytes)
            {
                throw new InvalidDataException("The release unpacks to more bytes than a release may have.");
            }
        }

        // Every name is checked before anything is written: one refused name and nothing is unpacked.
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int files = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            bool folder = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            string target = TargetOf(root, folder ? entry.FullName.TrimEnd('/', '\\') : entry.FullName);
            if (!folder && !targets.Add(target))
            {
                throw new InvalidDataException($"The release names '{entry.FullName}' twice (letter case aside); nothing is unpacked from it.");
            }

            files += folder ? 0 : 1;
        }

        if (files == 0)
        {
            throw new InvalidDataException("The release has no files.");
        }

        // .NET's own extraction writes the entries: it checks each path against the folder again, never overwrites a file, and reads no
        // entry past the size its header declares.
        archive.ExtractToDirectory(root, overwriteFiles: false);
        return files;
    }
}
