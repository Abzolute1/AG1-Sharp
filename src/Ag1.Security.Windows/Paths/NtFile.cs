using System.Runtime.InteropServices;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Wdk.Foundation;
using Windows.Wdk.Storage.FileSystem;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.IO;
using WdkInvoke = Windows.Wdk.PInvoke;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// File opens relative to a directory handle, and facts read from handles. A name passed here is one path
/// component; no path string for a model-supplied path ever reaches a Win32 path function
/// (design spec §7.7 PA-3).
/// </summary>
internal static unsafe class NtFile
{
    public const int NameNotFound = unchecked((int)0xC0000034);
    public const int PathNotFound = unchecked((int)0xC000003A);
    public const int NotADirectory = unchecked((int)0xC0000103);
    public const int AccessDenied = unchecked((int)0xC0000022);
    public const int NameCollision = unchecked((int)0xC0000035);
    public const int SharingViolation = unchecked((int)0xC0000043);
    public const int DeletePending = unchecked((int)0xC0000056);

    private const uint ReparsePointAttribute = 0x400;
    internal const int MaxPathChars = 33_000;

    /// <summary>
    /// Opens or creates <paramref name="name"/> inside <paramref name="parent"/>. The name itself is never followed:
    /// a symlink or junction is opened as the link, so the caller can see and refuse it.
    /// </summary>
    public static NTSTATUS OpenChild(
        SafeFileHandle parent,
        string name,
        FILE_ACCESS_RIGHTS access,
        FILE_SHARE_MODE share,
        NTCREATEFILE_CREATE_DISPOSITION disposition,
        NTCREATEFILE_CREATE_OPTIONS options,
        out SafeFileHandle handle)
    {
        bool held = false;
        parent.DangerousAddRef(ref held);
        try
        {
            fixed (char* chars = name)
            {
                var text = new UNICODE_STRING
                {
                    Buffer = new PWSTR(chars),
                    Length = (ushort)(name.Length * sizeof(char)),
                    MaximumLength = (ushort)(name.Length * sizeof(char)),
                };
                var attributes = new OBJECT_ATTRIBUTES
                {
                    Length = (uint)sizeof(OBJECT_ATTRIBUTES),
                    RootDirectory = new HANDLE(parent.DangerousGetHandle()),
                    ObjectName = &text,
                    Attributes = OBJECT_ATTRIBUTE_FLAGS.OBJ_CASE_INSENSITIVE,
                };
                return WdkInvoke.NtCreateFile(
                    out handle,
                    access | FILE_ACCESS_RIGHTS.SYNCHRONIZE,
                    in attributes,
                    out IO_STATUS_BLOCK _,
                    AllocationSize: null,
                    FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL,
                    share,
                    disposition,
                    options | NTCREATEFILE_CREATE_OPTIONS.FILE_OPEN_REPARSE_POINT | NTCREATEFILE_CREATE_OPTIONS.FILE_SYNCHRONOUS_IO_NONALERT,
                    EaBuffer: default);
            }
        }
        finally
        {
            if (held)
            {
                parent.DangerousRelease();
            }
        }
    }

    /// <summary>Opens a directory by its path with backup semantics and full sharing. For host-chosen paths only.</summary>
    public static SafeFileHandle OpenDirectoryByPath(string path)
    {
        SafeFileHandle handle = PInvoke.CreateFile(
            path,
            (uint)(FILE_ACCESS_RIGHTS.FILE_LIST_DIRECTORY | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES | FILE_ACCESS_RIGHTS.SYNCHRONIZE),
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            lpSecurityAttributes: null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT,
            hTemplateFile: null);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new WorkspacePathException(ErrorCodes.PathNotFound, $"The directory '{path}' could not be opened (error {error}).");
        }

        return handle;
    }

    /// <summary>
    /// The final path of the file or directory <paramref name="path"/> names, following every link on the way, or null when
    /// it cannot be opened. For host-chosen paths only: the places a grant must stay clear of (audit 2026-12-02, C9).
    /// </summary>
    public static string? FinalPathFollowingLinks(string path)
    {
        using SafeFileHandle handle = PInvoke.CreateFile(
            path,
            (uint)FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            lpSecurityAttributes: null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
            hTemplateFile: null);
        if (handle.IsInvalid)
        {
            return null;
        }

        try
        {
            return FinalPath(handle);
        }
        catch (WorkspacePathException)
        {
            return null;
        }
    }

    /// <summary>Whether the object behind the handle is a reparse point of any kind (PA-4).</summary>
    public static bool IsReparsePoint(SafeFileHandle handle) =>
        (Query<FILE_ATTRIBUTE_TAG_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileAttributeTagInfo).FileAttributes & ReparsePointAttribute) != 0;

    /// <summary>The volume serial number and 128-bit file id of the object behind the handle.</summary>
    public static (ulong VolumeSerial, UInt128 FileId) Identity(SafeFileHandle handle)
    {
        FILE_ID_INFO info = Query<FILE_ID_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileIdInfo);
        var id = new UInt128(
            MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(new ReadOnlySpan<FILE_ID_128>(in info.FileId))[8..]),
            MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(new ReadOnlySpan<FILE_ID_128>(in info.FileId))));
        return (info.VolumeSerialNumber, id);
    }

    /// <summary>When the object was last written and last changed (its data or its metadata), in 100 ns intervals since 1601.</summary>
    public static (long LastWrite, long Change) Times(SafeFileHandle handle)
    {
        FILE_BASIC_INFO info = Query<FILE_BASIC_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileBasicInfo);
        return (info.LastWriteTime, info.ChangeTime);
    }

    /// <summary>How many names the object has: more than one for a hard-linked file (audit 2026-12-02, C3).</summary>
    public static uint Links(SafeFileHandle handle) => Query<FILE_STANDARD_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo).NumberOfLinks;

    /// <summary>Whether the object is a directory, and its size in bytes.</summary>
    public static (bool IsDirectory, long Length) Standard(SafeFileHandle handle)
    {
        FILE_STANDARD_INFO info = Query<FILE_STANDARD_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo);
        return (info.Directory != 0, info.EndOfFile);
    }

    /// <summary>
    /// Whether the object no longer has a name: it was deleted or replaced after this handle was opened. A handle
    /// about which even that cannot be read is treated as still linked, so the stricter outcome applies.
    /// </summary>
    public static bool IsUnlinked(SafeFileHandle handle)
    {
        FILE_STANDARD_INFO info = default;
        return PInvoke.GetFileInformationByHandleEx(handle, FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo, MemoryMarshal.AsBytes(new Span<FILE_STANDARD_INFO>(ref info)))
            && (info.NumberOfLinks == 0 || info.DeletePending != 0);
    }
    /// <summary>
    /// The last component of the object's normalised name: its long name, whatever name was used to open it (PA-5).
    /// </summary>
    public static string NormalizedLeafName(SafeFileHandle handle) => NormalizedName(handle, leafOnly: true);

    private static string NormalizedName(SafeFileHandle handle, bool leafOnly)
    {
        byte[] buffer = new byte[sizeof(FILE_NAME_INFO) + (MaxPathChars * sizeof(char))];
        if (!PInvoke.GetFileInformationByHandleEx(handle, FILE_INFO_BY_HANDLE_CLASS.FileNormalizedNameInfo, buffer))
        {
            throw IoFailure("GetFileInformationByHandleEx(FileNormalizedNameInfo)");
        }

        fixed (byte* start = buffer)
        {
            var info = (FILE_NAME_INFO*)start;
            ReadOnlySpan<char> full = info->FileName.AsSpan((int)(info->FileNameLength / sizeof(char)));
            return leafOnly ? full[(full.LastIndexOf('\\') + 1)..].ToString() : full.ToString();
        }
    }

    /// <summary>The final DOS path of the object behind the handle, without the <c>\\?\</c> prefix.</summary>
    public static string FinalPath(SafeFileHandle handle) => FinalPath(handle, new char[MaxPathChars]).ToString();

    /// <summary>Resolve a handle in a workspace whose volume and root file ID have been checked.</summary>
    public static string WorkspacePathOf(SafeFileHandle handle, WorkspaceGrant grant) =>
        FinalPath(handle, new char[MaxPathChars], grant).ToString();

    // AppContainer can deny the DOS device lookup even when it permits querying the open file.
    // Use the drive of the verified grant only if Windows independently confirms the same volume
    // and a normalized name at that exact root or below its directory boundary. No file is reopened.
    internal static string PathOnGrantedVolume(SafeFileHandle handle, WorkspaceGrant grant)
    {
        string root = grant.RootPath;
        (ulong volume, UInt128 id) = Identity(handle);
        if (volume == grant.VolumeSerial && root.Length > 3 && char.IsAsciiLetter(root[0]) && root[1] == ':' && root[2] == '\\')
        {
            string name = NormalizedName(handle, leafOnly: false);
            ReadOnlySpan<char> prefix = root.AsSpan(2);
            bool sameRoot = id == grant.FileId && name.AsSpan().Equals(prefix, StringComparison.Ordinal);
            bool child = id != grant.FileId && name.Length > prefix.Length && name[prefix.Length] == '\\' && name.AsSpan().StartsWith(prefix, StringComparison.Ordinal);
            if (sameRoot || child)
            {
                return string.Concat(root.AsSpan(0, 2), name);
            }
        }

        throw new WorkspacePathException(ErrorCodes.PathIoFailed, "The open handle could not be verified against the workspace volume and path.");
    }

    /// <summary>The same final path in a buffer the caller can reuse while walking a tree.</summary>
    internal static ReadOnlySpan<char> FinalPath(SafeFileHandle handle, char[] buffer, WorkspaceGrant? workspace = null)
    {
        uint length = PInvoke.GetFinalPathNameByHandle(handle, buffer, GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_DOS);
        if (length == 0 && workspace is not null && Marshal.GetLastPInvokeError() == (int)WIN32_ERROR.ERROR_ACCESS_DENIED)
        {
            return PathOnGrantedVolume(handle, workspace);
        }

        if (length == 0 || length >= buffer.Length)
        {
            throw IoFailure("GetFinalPathNameByHandle");
        }

        ReadOnlySpan<char> path = buffer.AsSpan(0, (int)length);
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    /// <summary>The name of the file system of the volume the handle is on, for example <c>NTFS</c>.</summary>
    public static string FileSystemName(SafeFileHandle handle)
    {
        char[] name = new char[64];
        if (!PInvoke.GetVolumeInformationByHandle(handle, lpVolumeNameBuffer: default, name))
        {
            throw IoFailure("GetVolumeInformationByHandle");
        }

        return new string(name, 0, Array.IndexOf(name, '\0'));
    }

    /// <summary>
    /// Renames the open file to <paramref name="name"/> within the directory it is already in, with POSIX
    /// semantics. This is the native call: with no root directory and a name of one component, the file system
    /// renames in place. The Win32 wrapper is not used because it resolves a relative name against the process's
    /// current directory, which would move the file out of the workspace.
    /// </summary>
    public static NTSTATUS RenameInPlace(SafeFileHandle file, string name, bool replace)
    {
        const uint ReplaceIfExists = 0x1;
        const uint PosixSemantics = 0x2;
        byte[] buffer = new byte[sizeof(FILE_RENAME_INFORMATION) + (name.Length * sizeof(char))];
        fixed (byte* start = buffer)
        {
            var info = (FILE_RENAME_INFORMATION*)start;
            info->Anonymous.Flags = PosixSemantics | (replace ? ReplaceIfExists : 0);
            info->FileNameLength = (uint)(name.Length * sizeof(char));
            name.CopyTo(info->FileName.AsSpan(name.Length));
        }

        return WdkInvoke.NtSetInformationFile(file, out IO_STATUS_BLOCK _, buffer, FILE_INFORMATION_CLASS.FileRenameInformationEx);
    }

    /// <summary>Marks the open file for deletion when its last handle closes. The handle needs delete access.</summary>
    public static bool DeleteOnClose(SafeFileHandle file) =>
        PInvoke.SetFileInformationByHandle(file, FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfo, [1]);

    /// <summary>Flushes the file's data and metadata to the device.</summary>
    public static void Flush(SafeFileHandle file)
    {
        if (!PInvoke.FlushFileBuffers(file))
        {
            throw IoFailure("FlushFileBuffers");
        }
    }

    /// <summary>Maps the status of a failed open to the product's error for <paramref name="path"/>.</summary>
    public static WorkspacePathException OpenFailure(NTSTATUS status, WorkspacePath path) => status.Value switch
    {
        NameNotFound or PathNotFound or NotADirectory => new WorkspacePathException(ErrorCodes.PathNotFound, $"'{path}' does not exist."),

        // A file another program is deleting has no future: it is reported absent, which a compare-and-swap
        // write turns into its own refusal (the name is still taken) and a read into "not found".
        DeletePending => new WorkspacePathException(ErrorCodes.PathNotFound, $"'{path}' is being deleted."),
        AccessDenied => new WorkspacePathException(ErrorCodes.PathAccessDenied, $"Access to '{path}' is denied."),
        _ => new WorkspacePathException(ErrorCodes.PathIoFailed, $"'{path}' could not be opened (status 0x{status.Value:X8})."),
    };

    public static WorkspacePathException IoFailure(string function) =>
        new(ErrorCodes.PathIoFailed, $"{function} failed with error {Marshal.GetLastPInvokeError()}.");

    private static T Query<T>(SafeFileHandle handle, FILE_INFO_BY_HANDLE_CLASS informationClass)
        where T : unmanaged
    {
        T value = default;
        if (!PInvoke.GetFileInformationByHandleEx(handle, informationClass, MemoryMarshal.AsBytes(new Span<T>(ref value))))
        {
            throw IoFailure($"GetFileInformationByHandleEx({informationClass})");
        }

        return value;
    }
}
