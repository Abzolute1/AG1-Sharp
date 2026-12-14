using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Wdk.Storage.FileSystem;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// The lock file a compare-and-swap writer holds beside its target for as long as it writes, renames and reads back
/// (<see cref="WorkspaceHandle.WriteAtomic"/>). It exists only while its creator holds it, so a reader can tell that a
/// replacement of the target is under way.
/// </summary>
internal static class WriteLocks
{
    private const int Attempts = 4_000;

    /// <summary>
    /// Takes the lock of <paramref name="path"/>'s last component in <paramref name="parent"/>, waiting a bounded while
    /// for another holder: compare-and-swap writers of one file are serialised by it. Without it two writers could both
    /// pass the comparison and the second would silently overwrite the first.
    /// </summary>
    public static SafeFileHandle Acquire(SafeFileHandle parent, WorkspacePath path)
    {
        string lockName = NameFor(path.Components[^1]);
        var spinner = default(SpinWait);
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            NTSTATUS status = NtFile.OpenChild(
                parent,
                lockName,
                FILE_ACCESS_RIGHTS.DELETE,
                FILE_SHARE_MODE.FILE_SHARE_NONE,
                NTCREATEFILE_CREATE_DISPOSITION.FILE_CREATE,
                NTCREATEFILE_CREATE_OPTIONS.FILE_NON_DIRECTORY_FILE | NTCREATEFILE_CREATE_OPTIONS.FILE_DELETE_ON_CLOSE,
                out SafeFileHandle held);
            if (status.Value >= 0)
            {
                return held;
            }

            held.Dispose();
            if (status.Value is not (NtFile.NameCollision or NtFile.SharingViolation or NtFile.DeletePending))
            {
                throw NtFile.OpenFailure(status, path);
            }

            if (status.Value == NtFile.DeletePending && NtFile.IsUnlinked(parent))
            {
                // Break-it pass, 2026-12-11: the folder itself is being deleted, not a lock being let go; nothing will become free.
                throw new WorkspacePathException(ErrorCodes.PathNotFound, $"'{path}' cannot be written: its folder is not there any more. The workspace, or this folder, was moved or removed while it was open.");
            }

            spinner.SpinOnce();
        }

        throw new WorkspacePathException(ErrorCodes.PathIoFailed, $"'{path}' is being written by someone else and did not become free.");
    }

    /// <summary>The name of the lock file of the target <paramref name="component"/>, in the same directory.</summary>
    public static string NameFor(string component) =>
        ".ag1s-lock-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(component.ToUpperInvariant())), 0, 8);

    /// <summary>
    /// Whether a writer holds, or is just releasing, the lock of <paramref name="component"/> in <paramref name="parent"/>.
    /// The lock is opened for its attributes only, which no share mode refuses: it opens while it exists, and a lock
    /// whose holder has just closed it answers that it is being deleted.
    /// </summary>
    public static bool IsHeld(SafeFileHandle parent, string component)
    {
        NTSTATUS status = NtFile.OpenChild(
            parent,
            NameFor(component),
            FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES,
            ComponentResolver.ShareAll,
            NTCREATEFILE_CREATE_DISPOSITION.FILE_OPEN,
            NTCREATEFILE_CREATE_OPTIONS.FILE_NON_DIRECTORY_FILE,
            out SafeFileHandle probe);
        probe.Dispose();
        return status.Value >= 0 || status.Value == NtFile.DeletePending;
    }
}
