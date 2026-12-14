using System.Globalization;
using System.Security.Cryptography;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>
/// Reads a skill's folder (skills of 2026-12-10): every file below it, each hashed as it is read, so the folder's digest says exactly
/// what was read. A folder that is a link or holds one is refused, since what a link leads to is not the folder the owner enabled; so is
/// one with more than <see cref="MaxFiles"/> files or <see cref="MaxBytes"/> bytes in all, and one without a <c>SKILL.md</c>.
/// </summary>
internal static class SkillFolderScan
{
    /// <summary>The name of a skill's main file.</summary>
    public const string MainFile = "SKILL.md";

    /// <summary>The most files a skill's folder may hold.</summary>
    public const int MaxFiles = 500;

    /// <summary>The most bytes a skill's folder may hold in all: 8 MiB.</summary>
    public const long MaxBytes = 8L * 1024 * 1024;

    /// <summary>The folder at <paramref name="path"/> as it is now.</summary>
    public static SkillFolder Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var files = new List<SkillFile>();
        byte[] main = [];
        try
        {
            var root = new DirectoryInfo(path);
            if (!root.Exists)
            {
                return Refused(path, "its folder does not exist");
            }

            if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return Refused(path, "its folder is a link, which AG1 does not follow");
            }

            long total = 0;
            var pending = new Stack<(DirectoryInfo Folder, string Prefix)>([(root, string.Empty)]);
            while (pending.TryPop(out (DirectoryInfo Folder, string Prefix) next))
            {
                foreach (FileSystemInfo entry in next.Folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = FileAttributes.None, IgnoreInaccessible = false, RecurseSubdirectories = false }))
                {
                    string relative = next.Prefix + entry.Name;
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        return Refused(path, $"it holds a link, {relative}, which AG1 does not follow");
                    }

                    if (entry is DirectoryInfo folder)
                    {
                        pending.Push((folder, relative + "/"));
                        continue;
                    }

                    if (files.Count == MaxFiles)
                    {
                        return Refused(path, string.Create(CultureInfo.InvariantCulture, $"it holds more than {MaxFiles} files"));
                    }

                    // Measured before it is read, so that one huge file is never read whole; and again as read, since it may have grown.
                    if (total + ((FileInfo)entry).Length > MaxBytes)
                    {
                        return TooLarge(path);
                    }

                    byte[] bytes = File.ReadAllBytes(entry.FullName);
                    total += bytes.Length;
                    if (total > MaxBytes)
                    {
                        return TooLarge(path);
                    }

                    files.Add(new SkillFile(relative, Sha256Digest.Compute(bytes).ToString(), bytes.Length));
                    if (next.Prefix.Length == 0 && string.Equals(entry.Name, MainFile, StringComparison.OrdinalIgnoreCase))
                    {
                        main = bytes;
                    }
                }
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return Refused(path, "its folder could not be read: " + unreadable.Message);
        }

        files.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));
        string digest = SkillDigest.Of(files);
        if (!files.Exists(static file => string.Equals(file.Path, MainFile, StringComparison.OrdinalIgnoreCase)))
        {
            return new SkillFolder(path, files, digest, null, "its folder has no SKILL.md");
        }

        SkillDocument? skill = SkillDocument.Parse(Path.GetFileName(path.TrimEnd('\\', '/')), main, out string? problem);
        return new SkillFolder(path, files, digest, skill, problem) { Main = main };
    }

    private static SkillFolder Refused(string path, string problem) => new(path, [], null, null, problem);

    private static SkillFolder TooLarge(string path) =>
        Refused(path, string.Create(CultureInfo.InvariantCulture, $"it holds more than {MaxBytes / (1024 * 1024)} MiB of files"));
}
