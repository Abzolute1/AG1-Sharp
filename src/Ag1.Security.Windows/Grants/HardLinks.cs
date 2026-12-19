using System.Globalization;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Paths;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The hard-linked files of a workspace (audit 2026-12-02, C3). A file has one access list whatever names it has, so the
/// write capability's inherited entry, propagated to the name inside the workspace, lands on a file whose other names may be
/// outside it (pnpm's store, the objects of <c>git clone --local</c>), and the write tier could rewrite it in place. A deny entry
/// does not stop a container (measured 2026-12-03: a deny for the write capability, or for each writing container's own SID,
/// left the file writable), so each file with more than one name gets a list of its own that inherits nothing: what it had, and
/// a read entry for the workspace's read capability. The files and their descriptors are recorded by file id, before any is
/// changed, in a list under the data root that the revoke reads back; a rename inside the workspace does not lose one.
/// </summary>
internal static class HardLinks
{
    /// <summary>The most hard-linked files a grant protects one by one; a tree with more is refused.</summary>
    public const int MaxFiles = 20_000;

    private const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    /// <summary>
    /// The file ids of every file below <paramref name="root"/> with more than one name, without entering a link. At most
    /// <see cref="MaxFiles"/> plus one are returned, so that the caller can refuse a tree with more.
    /// </summary>
    public static IReadOnlyList<UInt128> Find(string root, CancellationToken cancellationToken, InheritanceInventory? inventory = null)
    {
        var found = new List<UInt128>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None, IgnoreInaccessible = true };
        var files = new FileSystemEnumerable<(string Path, bool Directory)>(
            root,
            static (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.IsDirectory),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => (inventory is not null || !entry.IsDirectory) && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
            ShouldRecursePredicate = static (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
        };
        foreach ((string file, bool directory) in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A denied security descriptor must never hide a hard link from the original survey.
            using SafeFileHandle handle = ObjectAcl.OpenForSurvey(file, inventory is not null, out bool inspect);
            if (handle.IsInvalid)
            {
                continue;
            }

            if (!directory && NtFile.Links(handle) > 1)
            {
                found.Add(NtFile.Identity(handle).FileId);
                if (found.Count > MaxFiles)
                {
                    break;
                }
            }
            else if (inspect && !NtFile.IsReparsePoint(handle))
            {
                inventory!.Observe(handle, file, directory);
            }
        }

        return found;
    }

    /// <summary>Where the files a workspace's grant protects are recorded.</summary>
    public static string RecordPath(string dataRoot, WorkspaceId workspaceId) =>
        Path.Combine(dataRoot, "grants", workspaceId.Value.ToString("x32", CultureInfo.InvariantCulture) + ".links");

    /// <summary>
    /// Records each file's id and descriptor durably, then gives each, opened by id on the root's volume, a list of its own:
    /// protected from inheritance, so the grant's write entry never reaches it, holding what it had (as explicit entries) and a
    /// read entry for the workspace's read capability, so every tier still reads it.
    /// </summary>
    public static void Protect(string dataRoot, WorkspaceGrant grant, IReadOnlyList<UInt128> files)
    {
        string record = RecordPath(dataRoot, grant.WorkspaceId);
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        var originals = new List<(UInt128 File, RawSecurityDescriptor Descriptor)>();
        Each(grant.RootPath, files, (handle, name, file) => originals.Add((file, ObjectAcl.Read(handle, name))));
        using (var stream = new FileStream(record, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        using (var writer = new StreamWriter(stream))
        {
            foreach ((UInt128 file, RawSecurityDescriptor descriptor) in originals)
            {
                byte[] bytes = new byte[descriptor.BinaryLength];
                descriptor.GetBinaryForm(bytes, 0);
                writer.WriteLine(file.ToString("x32", CultureInfo.InvariantCulture) + " " + Convert.ToBase64String(bytes));
            }
        }

        var read = new SecurityIdentifier(grant.ReadSid);
        Each(grant.RootPath, [.. originals.Select(static original => original.File)], (handle, name, _) =>
        {
            RawSecurityDescriptor descriptor = ObjectAcl.Read(handle, name);
            var list = new RawAcl(GenericAcl.AclRevision, (descriptor.DiscretionaryAcl?.Count ?? 0) + 1);
            foreach (GenericAce ace in descriptor.DiscretionaryAcl ?? new RawAcl(GenericAcl.AclRevision, 0))
            {
                GenericAce copy = ace.Copy();
                copy.AceFlags &= ~AceFlags.Inherited;
                list.InsertAce(list.Count, copy);
            }

            list.InsertAce(list.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, (int)DirectoryAcl.Read, read, isCallback: false, opaque: null));
            ObjectAcl.Write(handle, name, new RawSecurityDescriptor(descriptor.ControlFlags | ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected, descriptor.Owner, descriptor.Group, descriptor.SystemAcl, list));
        });
    }

    /// <summary>Gives each file the record names its own descriptor back, byte for byte, if it still exists, then deletes the record; returns how many there were.</summary>
    public static int Release(string dataRoot, WorkspaceGrant grant)
    {
        string record = RecordPath(dataRoot, grant.WorkspaceId);
        if (!File.Exists(record))
        {
            return 0;
        }

        Dictionary<UInt128, RawSecurityDescriptor> originals = File.ReadAllLines(record)
            .Select(static line => line.Split(' ', 2))
            .Where(static parts => parts.Length == 2 && parts[0].Length == 32)
            .ToDictionary(
                static parts => UInt128.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                static parts => new RawSecurityDescriptor(Convert.FromBase64String(parts[1]), 0));
        if (Directory.Exists(grant.RootPath))
        {
            Each(grant.RootPath, [.. originals.Keys], (handle, name, file) => ObjectAcl.Write(handle, name, originals[file]));
        }

        File.Delete(record);
        return originals.Count;
    }

    /// <summary>Opens each file by its id on the volume of <paramref name="root"/>; a file that is gone is passed over.</summary>
    private static void Each(string root, IEnumerable<UInt128> files, Action<SafeFileHandle, string, UInt128> act)
    {
        using SafeFileHandle volume = NtFile.OpenDirectoryByPath(root);
        foreach (UInt128 file in files)
        {
            using SafeFileHandle handle = OpenById(volume, file, directoryAllowed: false);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                if (error is 2 or 3 or 0x57)
                {
                    continue;
                }

                throw new ContainmentException(ErrorCodes.GrantAclFailed, string.Create(CultureInfo.InvariantCulture, $"A hard-linked file of '{root}' (file id {file:x32}) could not be opened to change its access (error {error})."));
            }

            act(handle, string.Create(CultureInfo.InvariantCulture, $"{root} (file id {file:x32})"), file);
        }
    }
    internal static unsafe SafeFileHandle OpenById(SafeFileHandle volume, UInt128 file, bool directoryAllowed)
    {
        var descriptor = new FILE_ID_DESCRIPTOR { dwSize = (uint)sizeof(FILE_ID_DESCRIPTOR), Type = FILE_ID_TYPE.ExtendedFileIdType };
        Span<byte> id = MemoryMarshal.AsBytes(new Span<FILE_ID_128>(ref descriptor.Anonymous.ExtendedFileId));
        MemoryMarshal.Write(id, (ulong)file);
        MemoryMarshal.Write(id[8..], (ulong)(file >> 64));
        FILE_FLAGS_AND_ATTRIBUTES flags = FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT;
        if (directoryAllowed)
        {
            flags |= FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS;
        }

        return PInvoke.OpenFileById(volume, descriptor, ObjectAcl.ChangeAccess, ShareAll, null, flags);
    }
}
