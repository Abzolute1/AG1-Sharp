using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Paths;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// A legacy parent can cause Windows to change inheritance on its descendants as it
/// propagates a grant. Keep only file identities and stamps, never paths or access rules.
/// The hard-link survey visits each ordinary object before the grant changes the tree.
/// </summary>
internal sealed class InheritanceInventory
{
    private const int RecordBytes = 16 + 1 + 32;
    private readonly Dictionary<UInt128, InheritanceStamp> _entries = [];
    private readonly HashSet<string> _affected = new(StringComparer.Ordinal);

    public InheritanceInventory(string root, string original)
    {
        if (MayChange(new RawSecurityDescriptor(original)))
        {
            _affected.Add(root);
        }
    }

    public void Observe(SafeFileHandle handle, string path, bool directory)
    {
        RawSecurityDescriptor current = ObjectAcl.Read(handle, path);
        if (current.Owner is null || current.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected)
            || current.DiscretionaryAcl is null || (!MayChange(current) && !_affected.Contains(Path.GetDirectoryName(path)!)))
        {
            return;
        }

        if (directory)
        {
            _affected.Add(path);
        }

        _entries[NtFile.Identity(handle).FileId] = InheritanceStamp.Of(current);
    }

    private static bool MayChange(RawSecurityDescriptor descriptor)
    {
        if (!descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclAutoInherited))
        {
            return true;
        }

        if (descriptor.DiscretionaryAcl is { } acl)
        {
            foreach (GenericAce ace in acl)
            {
                if (ace is CommonAce { IsInherited: false, AceQualifier: AceQualifier.AccessAllowed })
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static string RecordPath(string root, WorkspaceGrant grant) =>
        Path.ChangeExtension(HardLinks.RecordPath(root, grant.WorkspaceId), ".inheritance");

    public void Save(string root, WorkspaceGrant grant)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        string path = RecordPath(root, grant);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
        using (var writer = new BinaryWriter(stream))
        {
            foreach ((UInt128 id, InheritanceStamp stamp) in _entries)
            {
                writer.Write((ulong)id);
                writer.Write((ulong)(id >> 64));
                writer.Write(stamp.Marked);
                writer.Write(Convert.FromHexString(stamp.Fingerprint));
            }
        }

        File.Move(temp, path);
    }

    public static void Release(string root, WorkspaceGrant grant)
    {
        string path = RecordPath(root, grant);
        if (File.Exists(path + ".tmp"))
        {
            File.Delete(path + ".tmp");
        }

        if (!File.Exists(path))
        {
            return;
        }

        if (Directory.Exists(grant.RootPath))
        {
            Restore(path, grant);
        }

        File.Delete(path);
    }

    private static void Restore(string path, WorkspaceGrant grant)
    {
        using SafeFileHandle volume = NtFile.OpenDirectoryByPath(grant.RootPath);
        if (NtFile.Identity(volume) != (grant.VolumeSerial, grant.FileId))
        {
            return;
        }

        string prefix = Path.TrimEndingDirectorySeparator(grant.RootPath) + Path.DirectorySeparatorChar;
        var pathBuffer = new char[NtFile.MaxPathChars];
        using var reader = new BinaryReader(File.OpenRead(path));
        while (reader.BaseStream.Length - reader.BaseStream.Position >= RecordBytes)
        {
            UInt128 id = reader.ReadUInt64() | ((UInt128)reader.ReadUInt64() << 64);
            bool marked = reader.ReadBoolean();
            var stamp = new InheritanceStamp(marked, Convert.ToHexString(reader.ReadBytes(32)));

            // An object that was replaced, moved elsewhere or had its permissions changed
            // is no longer ours to correct. Never follow a link or modify a shared file.
            using SafeFileHandle handle = HardLinks.OpenById(volume, id, directoryAllowed: true);
            if (handle.IsInvalid || NtFile.IsReparsePoint(handle) || (!NtFile.Standard(handle).IsDirectory && NtFile.Links(handle) > 1)
                || !NtFile.FinalPath(handle, pathBuffer).StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            stamp.Restore(handle, grant.RootPath);
        }
    }
}
