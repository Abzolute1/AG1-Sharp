using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Errors;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The access-control changes a grant makes to a directory: inheritable allow entries for capability SIDs, and
/// their exact removal. Setting the descriptor on the root propagates the entries to everything below it.
/// </summary>
internal static class DirectoryAcl
{
    /// <summary>
    /// Read and execute: what the toolchain capability gets, and on directories the workspace's read capability (list and
    /// traverse).
    /// </summary>
    public const FileSystemRights ReadAndExecute = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;

    /// <summary>Read without execute: what the workspace's read capability gets on files (audit 2026-12-02, C10).</summary>
    public const FileSystemRights Read = FileSystemRights.Read | FileSystemRights.Synchronize;

    /// <summary>Modify: what the write capability and the session scratch capability get.</summary>
    public const FileSystemRights Modify = FileSystemRights.Modify | FileSystemRights.Synchronize;

    private const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;

    /// <summary>The directory's owner, group and access list in SDDL form.</summary>
    public static string ReadSddl(string directory) => Run(
        directory,
        static info => info.GetAccessControl(Sections).GetSecurityDescriptorSddlForm(Sections));

    /// <summary>Adds one inheritable allow entry per SID. Existing entries for other identities are untouched.</summary>
    public static void Grant(string directory, params (string Sid, FileSystemRights Rights)[] entries) => Run(
        directory,
        info =>
        {
            DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
            foreach ((string sid, FileSystemRights rights) in entries)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(sid),
                    rights,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
            }

            info.SetAccessControl(security);
            return true;
        });

    /// <summary>Adds inheritable allow entries in one change, set by name, which propagates them to everything below.</summary>
    public static void Grant(string directory, IReadOnlyList<Entry> entries) => Run(
        directory,
        info =>
        {
            DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
            foreach (Entry entry in entries)
            {
                security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(entry.Sid), entry.Rights, entry.Inheritance, entry.Propagation, AccessControlType.Allow));
            }

            info.SetAccessControl(security);
            return true;
        });

    /// <summary>
    /// The entries of a workspace grant, set in one change: the read capability lists and traverses every directory and
    /// reads every file, and executes none (audit 2026-12-02, C10: a read-only tier does not run what is in the
    /// workspace); the write capability modifies, which includes execute.
    /// </summary>
    public static void GrantWorkspace(string directory, string readSid, string writeSid) => Run(
        directory,
        info =>
        {
            DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
            var read = new SecurityIdentifier(readSid);
            security.AddAccessRule(new FileSystemAccessRule(read, ReadAndExecute, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(read, Read, InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(writeSid),
                Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            info.SetAccessControl(security);
            return true;
        });

    /// <summary>Removes every explicit entry of the given SIDs; the inherited copies below disappear with them.</summary>
    public static void Remove(string directory, params string[] sids) => Run(
        directory,
        info =>
        {
            DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
            foreach (string sid in sids)
            {
                security.PurgeAccessRules(new SecurityIdentifier(sid));
            }

            info.SetAccessControl(security);
            return true;
        });

    /// <summary>
    /// Whether an explicit allow entry for <paramref name="sid"/> gives at least <paramref name="rights"/> on the
    /// directory and is inherited by the files and directories below it.
    /// </summary>
    public static bool AllowsBelow(string directory, string sid, FileSystemRights rights) => Run(
        directory,
        info =>
        {
            var identity = new SecurityIdentifier(sid);
            const InheritanceFlags Below = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (FileSystemAccessRule rule in info.GetAccessControl(AccessControlSections.Access).GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)))
            {
                if (rule.IdentityReference == identity && rule.AccessControlType == AccessControlType.Allow
                    && (rule.FileSystemRights & rights) == rights && (rule.InheritanceFlags & Below) == Below
                    && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
                {
                    return true;
                }
            }

            return false;
        });

    /// <summary>
    /// Whether every container can already read and execute the directory and everything below it, without an entry of the
    /// product's own (audit 2026-12-02, T1): an allow entry, explicit or inherited, for <c>ALL APPLICATION PACKAGES</c> or for
    /// <paramref name="toolchainSid"/> gives read and execute on the directory itself, another (or the same) is inherited by
    /// its files and subdirectories, and no deny entry for either applies. Generic rights are mapped to the file rights they
    /// stand for, as Program Files states its inherited entry in them.
    /// </summary>
    public static bool ContainersMayRead(string directory, string toolchainSid) => Run(
        directory,
        info =>
        {
            var identities = new[] { new SecurityIdentifier(AllApplicationPackages), new SecurityIdentifier(toolchainSid) };
            bool self = false, below = false;
            foreach (FileSystemAccessRule rule in info.GetAccessControl(AccessControlSections.Access).GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
            {
                if (!identities.Any(identity => identity == rule.IdentityReference))
                {
                    continue;
                }

                if (rule.AccessControlType == AccessControlType.Deny)
                {
                    return false;
                }

                bool readable = (Mapped(rule.FileSystemRights) & ReadAndExecute) == ReadAndExecute;
                self |= readable && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly);
                below |= readable && rule.InheritanceFlags.HasFlag(InheritanceFlags.ContainerInherit) && rule.InheritanceFlags.HasFlag(InheritanceFlags.ObjectInherit)
                    && !rule.PropagationFlags.HasFlag(PropagationFlags.NoPropagateInherit);
            }

            return self && below;
        });

    /// <summary>The SID of <c>ALL APPLICATION PACKAGES</c>, which Windows gives every AppContainer token.</summary>
    public const string AllApplicationPackages = "S-1-15-2-1";

    /// <summary>Whether the directory has an explicit entry for the SID.</summary>
    public static bool HasEntry(string directory, string sid) => Run(
        directory,
        info =>
        {
            var identity = new SecurityIdentifier(sid);
            foreach (FileSystemAccessRule rule in info.GetAccessControl(AccessControlSections.Access).GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)))
            {
                if (rule.IdentityReference == identity)
                {
                    return true;
                }
            }

            return false;
        });

    /// <summary>The file rights that generic rights stand for in an entry (the file object's generic mapping), with the rest kept.</summary>
    private static FileSystemRights Mapped(FileSystemRights rights)
    {
        const int GenericRead = unchecked((int)0x80000000), GenericWrite = 0x40000000, GenericExecute = 0x20000000, GenericAll = 0x10000000;
        int value = (int)rights;
        int mapped = value & 0x0FFFFFFF;
        mapped |= (value & GenericRead) != 0 ? (int)(FileSystemRights.Read | FileSystemRights.Synchronize) : 0;
        mapped |= (value & GenericWrite) != 0 ? (int)(FileSystemRights.Write | FileSystemRights.Synchronize) : 0;
        mapped |= (value & GenericExecute) != 0 ? (int)(FileSystemRights.ExecuteFile | FileSystemRights.ReadAttributes | FileSystemRights.ReadPermissions | FileSystemRights.Synchronize) : 0;
        mapped |= (value & GenericAll) != 0 ? (int)FileSystemRights.FullControl : 0;
        return (FileSystemRights)mapped;
    }

    private static T Run<T>(string directory, Func<DirectoryInfo, T> action)
    {
        try
        {
            return action(new DirectoryInfo(directory));
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or InvalidOperationException or ArgumentException or PrivilegeNotHeldException)
        {
            throw new ContainmentException(ErrorCodes.GrantAclFailed, $"The access control of '{directory}' could not be read or changed: {error.Message}", error);
        }
    }
}
