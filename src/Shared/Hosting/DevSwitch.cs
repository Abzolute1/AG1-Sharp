using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Hosting;

/// <summary>
/// Whether an AG1-dev switch (<see cref="HostEnvironment.DevHeadlessOwnerVariable"/>, <see cref="HostEnvironment.DevAutoApproveVariable"/>)
/// is honoured: set to <c>1</c>, and the data directory served is not the user's own default one. The default directory is
/// recognised by what it is, not by how it is spelled: a junction, a short name, a <c>subst</c> drive, <c>\\?\</c>, another case or
/// <c>.</c> segments reach the owner's journal through a pipe of their own, so a comparison of strings would let them through.
/// Linked into the Host, <c>ag1s</c> and the desktop, so that the three decide alike.
/// </summary>
internal static partial class DevSwitch
{
    private const uint FileReadAttributes = 0x80;
    private const uint ShareAll = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x0200_0000;
    private const uint OpenReparsePoint = 0x0020_0000;
    private const int FileIdInformationClass = 18;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    /// <summary>Whether a switch whose variable is <paramref name="value"/> is on for a process that serves <paramref name="servedDirectory"/>.</summary>
    /// <param name="value">The variable's value; only <c>1</c> turns the switch on.</param>
    /// <param name="servedDirectory">The data directory the Host serves, or the one the client's Host serves.</param>
    /// <param name="localApplicationData">The user's local application data directory, which holds the default one.</param>
    public static bool Honoured(string? value, string servedDirectory, string localApplicationData) =>
        string.Equals(value, "1", StringComparison.Ordinal)
        && !IsDefaultDirectory(servedDirectory, HostEnvironment.DefaultDirectory(localApplicationData));

    /// <summary>
    /// Whether the switch <paramref name="name"/> is on for a client, whose Host serves the data directory <c>AG1S_DATA_DIR</c> names,
    /// or the default one when it names none.
    /// </summary>
    /// <param name="name">The switch's variable.</param>
    /// <param name="variable">Reads the process's environment.</param>
    /// <param name="localApplicationData">The user's local application data directory, which holds the default one.</param>
    public static bool InEnvironment(string name, Func<string, string?> variable, string localApplicationData)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return Honoured(variable(name), HostEnvironment.DataDirectory(localApplicationData, variable(HostEnvironment.DataDirectoryVariable)), localApplicationData);
    }

    /// <summary>
    /// Whether <paramref name="directory"/> is <paramref name="defaultDirectory"/>. Each path is taken as its nearest existing
    /// ancestor, by volume serial and 128-bit file id through a handle that follows links, and the names below it, compared
    /// without case; for a directory that exists that is its own identity. When either cannot be told for certain (no access,
    /// a link to nothing, a path Windows refuses, a volume without file ids), the answer is yes, so that the switch is off.
    /// </summary>
    public static bool IsDefaultDirectory(string directory, string defaultDirectory) =>
        KeyOf(directory) is not { } one || KeyOf(defaultDirectory) is not { } other || one == other;

    private static (ulong Volume, UInt128 File, string Below)? KeyOf(string path)
    {
        string current;
        try
        {
            current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception refused) when (refused is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        string below = string.Empty;
        while (true)
        {
            using SafeFileHandle handle = CreateFile(current, FileReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics, 0);
            if (!handle.IsInvalid)
            {
                return GetFileInformationByHandleEx(handle, FileIdInformationClass, out FileIdInfo info, (uint)Marshal.SizeOf<FileIdInfo>())
                    ? (info.VolumeSerialNumber, new UInt128(info.FileIdHigh, info.FileIdLow), below.ToUpperInvariant())
                    : null;
            }

            int error = Marshal.GetLastPInvokeError();
            if ((error != ErrorFileNotFound && error != ErrorPathNotFound) || IsLink(current)
                || Path.GetDirectoryName(current) is not { } parent || Path.GetFileName(current) is not { Length: > 0 } name)
            {
                return null;
            }

            below = below.Length == 0 ? name : name + "\\" + below;
            current = Path.TrimEndingDirectorySeparator(parent);
        }
    }

    /// <summary>Whether <paramref name="path"/> is itself there as a link, whose target is missing.</summary>
    private static bool IsLink(string path)
    {
        using SafeFileHandle handle = CreateFile(path, FileReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics | OpenReparsePoint, 0);
        return !handle.IsInvalid;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out FileIdInfo information, uint size);

    /// <summary><c>FILE_ID_INFO</c>: the volume's serial number and the file's 128-bit id, low half first.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }
}
