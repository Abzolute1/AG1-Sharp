using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Probe.Run;

/// <summary>
/// File system calls made the way any program inside a tier would make them: one plain call each, by path. Every
/// method returns the Win32 error of the decisive call, 0 when it succeeded.
/// </summary>
internal static class Files
{
    /// <summary><c>GENERIC_READ</c>.</summary>
    public const uint GenericRead = 0x8000_0000;

    /// <summary><c>GENERIC_WRITE</c>.</summary>
    public const uint GenericWrite = 0x4000_0000;

    /// <summary><c>FILE_ADD_FILE</c>: the right to create a file in a directory, and nothing else.</summary>
    public const uint AddFile = 0x0000_0002;

    private const uint Delete = 0x0001_0000;

    /// <summary><c>FILE_WRITE_ATTRIBUTES</c>: the one right <c>SetFileTime</c> needs.</summary>
    private const uint WriteAttributes = 0x0000_0100;
    private const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    /// <summary>Creates a new file. A file that must leave no trace is deleted by the system as it is closed.</summary>
    public static uint Create(string path, bool leaveNoTrace = false)
    {
        uint access = leaveNoTrace ? GenericWrite | Delete : GenericWrite;
        FILE_FLAGS_AND_ATTRIBUTES flags = leaveNoTrace
            ? FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_DELETE_ON_CLOSE
            : FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL;
        using SafeFileHandle handle = PInvoke.CreateFile(path, access, ShareAll, null, FILE_CREATION_DISPOSITION.CREATE_NEW, flags, null);
        return handle.IsInvalid ? LastError() : 0;
    }

    /// <summary>Opens an existing file or directory with the given access and closes it again.</summary>
    public static uint Open(string path, uint access)
    {
        using SafeFileHandle handle = PInvoke.CreateFile(path, access, ShareAll, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS, null);
        return handle.IsInvalid ? LastError() : 0;
    }

    /// <summary>Opens an existing file and reads its first byte. The byte is not kept.</summary>
    public static uint Read(string path)
    {
        using SafeFileHandle handle = PInvoke.CreateFile(path, GenericRead, ShareAll, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL, null);
        if (handle.IsInvalid)
        {
            return LastError();
        }

        Span<byte> first = stackalloc byte[1];
        return PInvoke.ReadFile(handle, first) ? 0 : LastError();
    }

    /// <summary>Opens an existing file and writes over its beginning.</summary>
    public static uint Overwrite(string path)
    {
        using SafeFileHandle handle = PInvoke.CreateFile(path, GenericWrite, ShareAll, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL, null);
        if (handle.IsInvalid)
        {
            return LastError();
        }

        return PInvoke.WriteFile(handle, "overwritten by ag1s-probe"u8) ? 0 : LastError();
    }

    /// <summary>Deletes a file.</summary>
    public static uint Remove(string path) => PInvoke.DeleteFile(path) ? 0 : LastError();

    /// <summary>Renames a file within its directory.</summary>
    public static uint Rename(string from, string to) => PInvoke.MoveFileEx(from, to, default) ? 0 : LastError();

    /// <summary>Makes a file read-only, or ordinary again.</summary>
    public static uint SetReadOnly(string path, bool readOnly) =>
        PInvoke.SetFileAttributes(path, readOnly ? FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_READONLY : FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL) ? 0 : LastError();

    /// <summary>
    /// Sets the creation, last-access and last-write times of a file to <paramref name="utc"/> with one
    /// <c>SetFileTime</c>, on a handle opened for nothing but writing attributes.
    /// </summary>
    public static uint SetTimes(string path, DateTime utc)
    {
        using SafeFileHandle handle = PInvoke.CreateFile(path, WriteAttributes, ShareAll, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL, null);
        if (handle.IsInvalid)
        {
            return LastError();
        }

        long ticks = utc.ToFileTimeUtc();
        var time = new System.Runtime.InteropServices.ComTypes.FILETIME { dwLowDateTime = unchecked((int)ticks), dwHighDateTime = (int)(ticks >> 32) };
        return PInvoke.SetFileTime(handle, time, time, time) ? 0 : LastError();
    }

    /// <summary>Asks for the first entry of a directory.</summary>
    public static uint Enumerate(string directory)
    {
        using FindCloseSafeHandle handle = PInvoke.FindFirstFile(Path.Combine(directory, "*"), out _);
        return handle.IsInvalid ? LastError() : 0;
    }

    /// <summary>The error of the call that just failed, or <see cref="Attempt.NoError"/> when it left none (revision 14, Y1).</summary>
    private static uint LastError()
    {
        int error = Marshal.GetLastPInvokeError();
        return error == 0 ? Attempt.NoError : (uint)error;
    }
}
