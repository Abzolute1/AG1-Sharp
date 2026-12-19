using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// Explicit entries on one file or folder, changed through a handle to it and to nothing else (audit 2026-12-02, W and C3).
/// The descriptor is read and written with <c>GetKernelObjectSecurity</c> and <c>SetKernelObjectSecurity</c>, which never
/// walk the tree below: a name-based change (<c>SetNamedSecurityInfo</c>, what <see cref="DirectoryInfo"/> uses) would
/// re-propagate the inherited entries of every file under a folder such as the user's Documents. A link is opened as the
/// link, never followed.
/// </summary>
internal static unsafe class ObjectAcl
{
    private const uint ReadAttributes = 0x0080;
    private const uint ReadControl = 0x0002_0000 | ReadAttributes;
    private const uint WriteDac = 0x0004_0000;
    private const int ErrorInsufficientBuffer = 122;
    private const int MaxReadAttempts = 8;
    private const OBJECT_SECURITY_INFORMATION OwnerAndDacl = OBJECT_SECURITY_INFORMATION.OWNER_SECURITY_INFORMATION | OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION;

    /// <summary>Whether the current user may change the access list of <paramref name="path"/>: it opens with <c>WRITE_DAC</c>.</summary>
    public static bool MayChange(string path)
    {
        using SafeFileHandle handle = Open(path, ChangeAccess);
        return !handle.IsInvalid;
    }

    /// <summary>Whether <paramref name="path"/> has an explicit entry of <paramref name="type"/> for <paramref name="sid"/>.</summary>
    public static bool HasExplicit(string path, string sid, AccessControlType type)
    {
        using SafeFileHandle handle = Open(path, ReadControl);
        if (handle.IsInvalid)
        {
            throw Failure(path, "it could not be opened");
        }

        return Ours(Read(handle, path).DiscretionaryAcl, sid, type).Length > 0;
    }

    /// <summary>Adds one non-inheriting entry to this object alone; nothing below it changes.</summary>
    public static void Add(string path, string sid, FileSystemRights rights, AccessControlType type)
    {
        using SafeFileHandle handle = OpenToChange(path);
        Add(handle, path, sid, rights, type);
    }

    /// <summary>Removes every explicit entry of <paramref name="type"/> for <paramref name="sid"/> from this object alone.</summary>
    public static void Remove(string path, string sid, AccessControlType type)
    {
        using SafeFileHandle handle = OpenToChange(path);
        Remove(handle, path, sid, type);
    }

    /// <summary>The access a handle needs to change the object's entries.</summary>
    public const uint ChangeAccess = ReadControl | WriteDac;

    /// <summary>
    /// Adds one non-inheriting entry to the object <paramref name="handle"/> was opened on (with <see cref="ChangeAccess"/>),
    /// unless it has an explicit entry of that type for the SID already; <paramref name="name"/> names it in errors. A deny entry
    /// goes first, an allow entry after the last explicit one, so the list stays in canonical order; nothing else of the
    /// descriptor changes.
    /// </summary>
    public static void Add(SafeFileHandle handle, string name, string sid, FileSystemRights rights, AccessControlType type)
    {
        RawSecurityDescriptor descriptor = Read(handle, name);
        RawAcl list = descriptor.DiscretionaryAcl ?? new RawAcl(GenericAcl.AclRevision, 1);
        if (Ours(list, sid, type).Length > 0)
        {
            return;
        }

        int at = type == AccessControlType.Deny ? 0 : Enumerable.Range(0, list.Count).TakeWhile(index => !list[index].AceFlags.HasFlag(AceFlags.Inherited)).Count();
        list.InsertAce(at, new CommonAce(AceFlags.None, type == AccessControlType.Deny ? AceQualifier.AccessDenied : AceQualifier.AccessAllowed, (int)rights, new SecurityIdentifier(sid), isCallback: false, opaque: null));
        Write(handle, name, new RawSecurityDescriptor(descriptor.ControlFlags | ControlFlags.DiscretionaryAclPresent, descriptor.Owner, descriptor.Group, descriptor.SystemAcl, list));
    }

    /// <summary>Removes every explicit entry of <paramref name="type"/> for <paramref name="sid"/> from the object <paramref name="handle"/> was opened on.</summary>
    public static void Remove(SafeFileHandle handle, string name, string sid, AccessControlType type)
    {
        RawSecurityDescriptor descriptor = Read(handle, name);
        int[] ours = descriptor.DiscretionaryAcl is { } list ? Ours(list, sid, type) : [];
        if (ours.Length == 0)
        {
            return;
        }

        foreach (int index in ours.Reverse())
        {
            descriptor.DiscretionaryAcl!.RemoveAce(index);
        }

        Write(handle, name, descriptor);
    }

    private static int[] Ours(RawAcl? list, string sid, AccessControlType type)
    {
        if (list is null)
        {
            return [];
        }

        var identity = new SecurityIdentifier(sid);
        AceQualifier qualifier = type == AccessControlType.Deny ? AceQualifier.AccessDenied : AceQualifier.AccessAllowed;
        return [.. Enumerable.Range(0, list.Count).Where(index => list[index] is CommonAce ace && ace.AceQualifier == qualifier && !ace.AceFlags.HasFlag(AceFlags.Inherited) && ace.SecurityIdentifier == identity)];
    }

    /// <summary>
    /// Named propagation can add SE_DACL_AUTO_INHERITED to a legacy root even after our last entry is gone.
    /// Clear that bit on the live descriptor only if doing so reproduces the original owner and access list.
    /// Never replay saved entries over changes someone else made while the grant was active.
    /// </summary>
    internal static void RestoreInheritanceMark(string path, string preGrantSddl)
    {
        const ControlFlags marker = ControlFlags.DiscretionaryAclAutoInherited;
        var before = new RawSecurityDescriptor(preGrantSddl);
        if (before.ControlFlags.HasFlag(marker) || before.Owner is null)
        {
            return;
        }

        using SafeFileHandle handle = OpenToChange(path);
        RawSecurityDescriptor current = Read(handle, path);
        if (!current.ControlFlags.HasFlag(marker) || current.Owner != before.Owner)
        {
            return;
        }

        current.SetFlags(current.ControlFlags & ~marker);
        const AccessControlSections access = AccessControlSections.Access;
        if (string.Equals(current.GetSddlForm(access), before.GetSddlForm(access), StringComparison.Ordinal))
        {
            Write(handle, path, current);
        }
    }

    internal static SafeFileHandle OpenToChange(string path)
    {
        SafeFileHandle handle = Open(path, ChangeAccess);
        if (handle.IsInvalid)
        {
            ContainmentException failure = Failure(path, "it could not be opened to change its access");
            handle.Dispose();
            throw failure;
        }

        return handle;
    }

    /// <summary>Writes the descriptor's DACL, with its control flags, to this object alone.</summary>
    internal static void Write(SafeFileHandle handle, string path, RawSecurityDescriptor descriptor)
    {
        // The file system keeps SE_DACL_AUTO_INHERITED only when the write asks for it (measured 2026-12-03: without the request
        // bit the mark is dropped, which changes how the folder's children inherit afterwards).
        if (descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclAutoInherited))
        {
            descriptor = new RawSecurityDescriptor(descriptor.ControlFlags | ControlFlags.DiscretionaryAclAutoInheritRequired, descriptor.Owner, descriptor.Group, descriptor.SystemAcl, descriptor.DiscretionaryAcl);
        }

        byte[] bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        fixed (byte* start = bytes)
        {
            // Whether the list inherits is said explicitly, or the file system keeps what it had.
            OBJECT_SECURITY_INFORMATION what = OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION
                | (descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected) ? OBJECT_SECURITY_INFORMATION.PROTECTED_DACL_SECURITY_INFORMATION : OBJECT_SECURITY_INFORMATION.UNPROTECTED_DACL_SECURITY_INFORMATION);
            if (!PInvoke.SetKernelObjectSecurity(handle, what, new PSECURITY_DESCRIPTOR(start)))
            {
                throw Failure(path, "its access list could not be written");
            }
        }
    }

    /// <summary>The object's owner and DACL as the system holds them, control flags included.</summary>
    internal static RawSecurityDescriptor Read(SafeFileHandle handle, string path)
    {
        // The descriptor can grow between asking its size and reading it, when another program changes the same folder's list
        // at that moment (seen 2026-12-03 on the user's AppData\Local, error 122): the read is then asked again at the new size.
        PInvoke.GetKernelObjectSecurity(handle, (uint)OwnerAndDacl, default, 0, out uint needed);
        for (int attempt = 0; ; attempt++)
        {
            byte[] descriptor = new byte[needed];
            fixed (byte* bytes = descriptor)
            {
                uint grown = 0;
                if (needed > 0 && PInvoke.GetKernelObjectSecurity(handle, (uint)OwnerAndDacl, new PSECURITY_DESCRIPTOR(bytes), needed, out grown))
                {
                    return new RawSecurityDescriptor(descriptor, 0);
                }

                if (needed == 0 || attempt == MaxReadAttempts - 1 || Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer || grown <= needed)
                {
                    throw Failure(path, "its access list could not be read");
                }

                needed = grown;
            }
        }
    }

    private static SafeFileHandle Open(string path, uint access) => PInvoke.CreateFile(
        path,
        access,
        FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
        null,
        FILE_CREATION_DISPOSITION.OPEN_EXISTING,
        FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT,
        null);

    private static ContainmentException Failure(string path, string what) =>
        new(ErrorCodes.GrantAclFailed, $"The access control of '{path}' could not be changed: {what} (error {Marshal.GetLastPInvokeError()}).");
}
