using Microsoft.Win32.SafeHandles;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// A file opened as design spec §7.8 step 1 opens an executable, each component without following a link and
/// with read sharing only, and held open. While it is held the file can be read and started, but not written,
/// renamed or deleted (measured on 26200: M3 of design notes). The Host holds the
/// installed client this way and recognises it by volume serial and file id (revision 19, S-P3-43).
/// </summary>
public sealed class HeldFile : IDisposable
{
    private const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    private readonly SafeFileHandle _handle;

    private HeldFile(string path, ulong volumeSerial, UInt128 fileId, SafeFileHandle handle)
    {
        Path = path;
        VolumeSerial = volumeSerial;
        FileId = fileId;
        _handle = handle;
    }

    /// <summary>The full path the file was opened by.</summary>
    public string Path { get; }

    /// <summary>The serial number of the file's volume.</summary>
    public ulong VolumeSerial { get; }

    /// <summary>The file's 128-bit id.</summary>
    public UInt128 FileId { get; }

    /// <summary>Opens and holds <paramref name="path"/>; null when it is not a file reached without a link, or cannot be held.</summary>
    public static HeldFile? Open(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        AbsolutePath.Outcome outcome = AbsolutePath.Open(full, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ, FILE_SHARE_MODE.FILE_SHARE_READ, directory: false, out SafeFileHandle handle);
        if (outcome != AbsolutePath.Outcome.Opened)
        {
            handle.Dispose();
            return null;
        }

        (ulong volume, UInt128 id) = NtFile.Identity(handle);
        return new HeldFile(full, volume, id, handle);
    }

    /// <summary>Whether <paramref name="path"/>, reached without following a link, is this very file.</summary>
    public bool IsSameFile(string path)
    {
        if (!System.IO.Path.IsPathFullyQualified(path))
        {
            return false;
        }

        AbsolutePath.Outcome outcome = AbsolutePath.Open(System.IO.Path.GetFullPath(path), FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, ShareAll, directory: false, out SafeFileHandle handle);
        using (handle)
        {
            return outcome == AbsolutePath.Outcome.Opened && NtFile.Identity(handle) == (VolumeSerial, FileId);
        }
    }

    public void Dispose() => _handle.Dispose();
}
