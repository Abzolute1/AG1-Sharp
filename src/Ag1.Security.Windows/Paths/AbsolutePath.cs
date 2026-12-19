using Microsoft.Win32.SafeHandles;
using Windows.Wdk.Storage.FileSystem;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// Opens a host-chosen full path (an executable, a directory to grant) by walking it from the drive root one
/// component at a time and never following a link. What comes back is a handle to exactly the object named, or
/// the reason there is none.
/// </summary>
internal static class AbsolutePath
{
    private const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    /// <summary>How a walk ended.</summary>
    public enum Outcome
    {
        /// <summary>The object was opened.</summary>
        Opened = 0,

        /// <summary>The path is not of the form <c>X:\name\…</c>, or some part of it does not exist.</summary>
        NotFound,

        /// <summary>A component, or the object itself, is a symlink, junction or other reparse point.</summary>
        ReparsePoint,

        /// <summary>The object exists but could not be opened with the access and sharing asked for.</summary>
        Unavailable,
    }

    /// <summary>Whether <paramref name="path"/> names a drive root such as <c>C:\</c>.</summary>
    public static bool IsDriveRoot(string path) => path.Length == 3 && IsOnDrive(path);

    /// <summary>Whether <paramref name="path"/> starts with a drive letter, a colon and a backslash.</summary>
    public static bool IsOnDrive(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';

    /// <summary>Walks to the object and opens it. The handle is valid only when the outcome is <see cref="Outcome.Opened"/>.</summary>
    /// <param name="path">A full path on a drive.</param>
    /// <param name="access">The access wanted on the object itself.</param>
    /// <param name="share">The sharing allowed on the object itself.</param>
    /// <param name="directory">Whether the object must be a directory or must be a file.</param>
    /// <param name="handle">The opened object.</param>
    public static Outcome Open(string path, FILE_ACCESS_RIGHTS access, FILE_SHARE_MODE share, bool directory, out SafeFileHandle handle)
    {
        handle = new SafeFileHandle(nint.Zero, ownsHandle: false);
        if (!IsOnDrive(path) || !Directory.Exists(path[..3]))
        {
            return Outcome.NotFound;
        }

        string[] components = path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        SafeFileHandle? current = NtFile.OpenDirectoryByPath(path[..3]);
        try
        {
            for (int index = 0; index < components.Length; index++)
            {
                bool last = index == components.Length - 1;
                NTCREATEFILE_CREATE_OPTIONS kind = last && !directory ? NTCREATEFILE_CREATE_OPTIONS.FILE_NON_DIRECTORY_FILE : NTCREATEFILE_CREATE_OPTIONS.FILE_DIRECTORY_FILE;
                NTSTATUS status = NtFile.OpenChild(
                    current,
                    components[index],
                    last ? access : FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES,
                    last ? share : ShareAll,
                    NTCREATEFILE_CREATE_DISPOSITION.FILE_OPEN,
                    kind,
                    out SafeFileHandle next);
                current.Dispose();
                current = next;
                Outcome outcome = Judge(status, current);
                if (outcome != Outcome.Opened)
                {
                    return outcome;
                }
            }

            if (components.Length == 0 && !directory)
            {
                return Outcome.NotFound;
            }

            handle = current;
            current = null;
            return Outcome.Opened;
        }
        finally
        {
            // Keep ownership until every component has been checked. Querying the tag can itself fail.
            current?.Dispose();
        }
    }

    private static Outcome Judge(NTSTATUS status, SafeFileHandle opened)
    {
        if (status.Value is NtFile.NameNotFound or NtFile.PathNotFound or NtFile.NotADirectory)
        {
            return Outcome.NotFound;
        }

        if (status.Value < 0)
        {
            return Outcome.Unavailable;
        }

        return NtFile.IsReparsePoint(opened) ? Outcome.ReparsePoint : Outcome.Opened;
    }
}
