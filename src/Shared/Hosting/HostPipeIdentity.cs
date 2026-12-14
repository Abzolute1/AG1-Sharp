using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Hosting;

/// <summary>
/// Who serves the Host's pipe, as a client sees it (audit 2026-12-02, P2). The client end is opened only on a pipe the current
/// user owns (<see cref="PipeOptions.CurrentUserOnly"/>), at identification level, so the server can learn who connected but
/// never act as them; then the process at the server end (<c>GetNamedPipeServerProcessId</c>) must run the very file the client
/// expects: by volume serial and 128-bit file id, as the Host recognises its installed clients. Linked into <c>ag1s</c> and the
/// desktop, which name no Windows-specific library of the Host.
/// </summary>
internal static partial class HostPipeIdentity
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int FileIdInformationClass = 18;
    private const int MaxPath = 32_768;

    /// <summary>The client end of <paramref name="pipeName"/>, not yet connected.</summary>
    public static NamedPipeClientStream CreateClient(string pipeName) =>
        new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);

    /// <summary>Why the process that serves <paramref name="pipe"/> is not <paramref name="expectedServer"/>; null when it is.</summary>
    /// <param name="pipe">The connected client end.</param>
    /// <param name="expectedServer">The full path of the executable that must serve it.</param>
    public static string? Refusal(SafePipeHandle pipe, string expectedServer)
    {
        if (!GetNamedPipeServerProcessId(pipe, out uint processId))
        {
            return $"Windows would not say which process serves the Host's pipe (error {Marshal.GetLastPInvokeError()}).";
        }

        // The process is held open while its image is read, so its id cannot pass to another process meanwhile.
        using SafeProcessHandle process = OpenProcess(ProcessQueryLimitedInformation, inherit: false, processId);
        if (process.IsInvalid)
        {
            return $"the process that serves the Host's pipe (id {processId}) cannot be looked at by this user.";
        }

        if (ImageOf(process) is not { } image)
        {
            return $"the program of the process that serves the Host's pipe (id {processId}) cannot be read.";
        }

        return IsSameFile(image, expectedServer) ? null : $"the Host's pipe is served by {image} (process {processId}), not by {expectedServer}.";
    }

    /// <summary>Whether the two paths name one file: the same volume and the same file id, whatever the spelling.</summary>
    public static bool IsSameFile(string first, string second) =>
        Identity(first) is { } one && Identity(second) is { } other && one == other;

    private static (ulong Volume, UInt128 File)? Identity(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return null;
        }

        try
        {
            using SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReadIdentity(file);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static unsafe (ulong Volume, UInt128 File)? ReadIdentity(SafeFileHandle file)
    {
        FileIdInfo info;
        return GetFileInformationByHandleEx(file, FileIdInformationClass, &info, (uint)sizeof(FileIdInfo))
            ? (info.VolumeSerialNumber, new UInt128(info.FileIdHigh, info.FileIdLow))
            : null;
    }

    private static unsafe string? ImageOf(SafeProcessHandle process)
    {
        char[] buffer = new char[MaxPath];
        uint length = MaxPath;
        fixed (char* name = buffer)
        {
            return QueryFullProcessImageName(process, 0, name, ref length) ? new string(buffer, 0, (int)length) : null;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* name, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, FileIdInfo* information, uint size);

    /// <summary><c>FILE_ID_INFO</c>: the volume's serial number and the file's 128-bit id, low half first.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }
}
