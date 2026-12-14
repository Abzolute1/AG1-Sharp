using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Grants;

/// <summary>A directory someone asked to grant, as the file system describes it (design spec P2.4 contract 3 step 1).</summary>
/// <param name="Path">Its final path.</param>
/// <param name="VolumeSerial">The serial number of its volume.</param>
/// <param name="FileId">Its 128-bit file id.</param>
/// <param name="FileSystem">The file system of its volume, for example <c>NTFS</c>.</param>
internal sealed record GrantTarget(string Path, ulong VolumeSerial, UInt128 FileId, string FileSystem)
{
    /// <summary>The most entries a grant may propagate to (design spec P2.9).</summary>
    public const int MaxEntries = 500_000;

    private const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    /// <summary>
    /// Resolves <paramref name="directory"/> to the directory it names, without following a link anywhere on the way.
    /// </summary>
    /// <exception cref="GrantRefusedException">It is not a full drive path, does not exist, or is or passes through a link.</exception>
    public static GrantTarget Resolve(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal) || directory.StartsWith("//", StringComparison.Ordinal))
        {
            throw new GrantRefusedException(GrantRefusal.UncOrDevicePath, $"'{directory}' is a network or device path; only a directory on a local drive can be granted.");
        }

        // A path that is not fully qualified is left as it is; the walk below then finds no such drive path.
        string full = System.IO.Path.IsPathFullyQualified(directory) ? System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(directory)) : directory;
        AbsolutePath.Outcome outcome = AbsolutePath.Open(full, FILE_ACCESS_RIGHTS.FILE_LIST_DIRECTORY | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, ShareAll, directory: true, out SafeFileHandle handle);
        using (handle)
        {
            if (outcome == AbsolutePath.Outcome.ReparsePoint)
            {
                throw new GrantRefusedException(GrantRefusal.ReparsePoint, $"'{directory}' is a link or is reached through one.");
            }

            if (outcome != AbsolutePath.Outcome.Opened)
            {
                throw new GrantRefusedException(GrantRefusal.NotADirectory, $"'{directory}' is not an existing directory given by its full path.");
            }

            string path = NtFile.FinalPath(handle);
            (ulong volume, UInt128 fileId) = NtFile.Identity(handle);
            return new GrantTarget(path, volume, fileId, NtFile.FileSystemName(handle));
        }
    }

    /// <summary>
    /// Counts the files and directories below this directory, stopping one past the limit. Links are counted but
    /// not entered. This walks the tree, so it is asked only of a directory that no other rule refuses.
    /// </summary>
    public long CountEntries() => Survey(lookForCredentials: false).Count;

    /// <summary>
    /// Counts the files and directories below this directory as <see cref="CountEntries"/> does and, with
    /// <paramref name="lookForCredentials"/>, finds the first file below it that holds credentials
    /// (<see cref="CredentialFiles.Holds"/>): a toolchain is readable by every container of every workspace (audit 2026-12-02, C9).
    /// </summary>
    public (long Count, string? CredentialFile) Survey(bool lookForCredentials)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.None,
            IgnoreInaccessible = true,
        };
        long count = 0;
        string? credentials = null;
        // Each entry is the full path of a file whose name may hold credentials, and empty for every other entry.
        foreach (string candidate in new System.IO.Enumeration.FileSystemEnumerable<string>(
            Path,
            static (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.IsDirectory && CredentialFiles.IsCandidate(entry.FileName) ? entry.ToFullPath() : string.Empty,
            options)
        {
            ShouldRecursePredicate = static (ref System.IO.Enumeration.FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
        })
        {
            if (++count > MaxEntries)
            {
                break;
            }

            if (lookForCredentials && credentials is null && candidate.Length > 0 && CredentialFiles.Holds(candidate))
            {
                credentials = candidate;
            }
        }

        return (count, credentials);
    }
}
