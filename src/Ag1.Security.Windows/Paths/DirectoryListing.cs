using System.Runtime.InteropServices;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>Enumerates a directory through its handle, so the listing is of the directory that was resolved and checked.</summary>
internal static unsafe class DirectoryListing
{
    private const int BufferBytes = 64 * 1024;
    private const int NoMoreFiles = 18;
    private const uint DirectoryAttribute = 0x10;
    private const uint ReparsePointAttribute = 0x400;

    /// <summary>
    /// Returns the entries in ordinal name order; fails when there are more than <paramref name="maxEntries"/>. With
    /// <paramref name="ids"/>, each entry carries its 128-bit file id (<c>FileIdExtdDirectoryInfo</c>, plan revision 59,
    /// M3b), and a file system that cannot give it fails the listing.
    /// </summary>
    public static IReadOnlyList<WorkspaceEntry> Read(SafeFileHandle directory, int maxEntries, string description, bool ids = false)
    {
        List<WorkspaceEntry> entries = Collect(directory, maxEntries, ids, out bool more);
        return more ? throw new WorkspacePathException(ErrorCodes.PathLimitExceeded, $"'{description}' has more than {maxEntries} entries.") : entries;
    }

    /// <summary>
    /// Returns at most <paramref name="maxEntries"/> entries in ordinal name order (audit T15): of a larger directory the
    /// first ones the file system gives, with <paramref name="truncated"/> set, instead of a failure.
    /// </summary>
    public static IReadOnlyList<WorkspaceEntry> ReadUpTo(SafeFileHandle directory, int maxEntries, out bool truncated) =>
        Collect(directory, maxEntries, ids: false, out truncated);

    private static List<WorkspaceEntry> Collect(SafeFileHandle directory, int maxEntries, bool ids, out bool more)
    {
        var entries = new List<WorkspaceEntry>();
        byte[] buffer = new byte[BufferBytes];
        FILE_INFO_BY_HANDLE_CLASS mode = ids ? FILE_INFO_BY_HANDLE_CLASS.FileIdExtdDirectoryRestartInfo : FILE_INFO_BY_HANDLE_CLASS.FileFullDirectoryRestartInfo;
        more = false;
        while (!more && PInvoke.GetFileInformationByHandleEx(directory, mode, buffer))
        {
            mode = ids ? FILE_INFO_BY_HANDLE_CLASS.FileIdExtdDirectoryInfo : FILE_INFO_BY_HANDLE_CLASS.FileFullDirectoryInfo;
            more = ids ? !AddIdPage(buffer, entries, maxEntries) : !AddPage(buffer, entries, maxEntries);
        }

        if (!more && Marshal.GetLastPInvokeError() != NoMoreFiles)
        {
            throw NtFile.IoFailure(ids ? "GetFileInformationByHandleEx(FileIdExtdDirectoryInfo)" : "GetFileInformationByHandleEx(FileFullDirectoryInfo)");
        }

        entries.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        return entries;
    }

    /// <summary>Adds the entries of one page; false when it meets one more than <paramref name="maxEntries"/>.</summary>
    private static bool AddIdPage(byte[] buffer, List<WorkspaceEntry> entries, int maxEntries)
    {
        fixed (byte* start = buffer)
        {
            var info = (FILE_ID_EXTD_DIR_INFO*)start;
            while (true)
            {
                string name = info->FileName.AsSpan((int)(info->FileNameLength / sizeof(char))).ToString();
                if (name is not ("." or ".."))
                {
                    if (entries.Count == maxEntries)
                    {
                        return false;
                    }

                    bool isDirectory = (info->FileAttributes & DirectoryAttribute) != 0;
                    ReadOnlySpan<byte> id = MemoryMarshal.AsBytes(new ReadOnlySpan<FILE_ID_128>(in info->FileId));
                    entries.Add(new WorkspaceEntry(
                        name,
                        isDirectory,
                        (info->FileAttributes & ReparsePointAttribute) != 0,
                        isDirectory ? 0 : info->EndOfFile,
                        info->LastWriteTime,
                        new UInt128(MemoryMarshal.Read<ulong>(id[8..]), MemoryMarshal.Read<ulong>(id))));
                }

                if (info->NextEntryOffset == 0)
                {
                    return true;
                }

                info = (FILE_ID_EXTD_DIR_INFO*)((byte*)info + info->NextEntryOffset);
            }
        }
    }

    /// <summary>Adds the entries of one page; false when it meets one more than <paramref name="maxEntries"/>.</summary>
    private static bool AddPage(byte[] buffer, List<WorkspaceEntry> entries, int maxEntries)
    {
        fixed (byte* start = buffer)
        {
            var info = (FILE_FULL_DIR_INFO*)start;
            while (true)
            {
                string name = info->FileName.AsSpan((int)(info->FileNameLength / sizeof(char))).ToString();
                if (name is not ("." or ".."))
                {
                    if (entries.Count == maxEntries)
                    {
                        return false;
                    }

                    bool isDirectory = (info->FileAttributes & DirectoryAttribute) != 0;
                    entries.Add(new WorkspaceEntry(name, isDirectory, (info->FileAttributes & ReparsePointAttribute) != 0, isDirectory ? 0 : info->EndOfFile, info->LastWriteTime));
                }

                if (info->NextEntryOffset == 0)
                {
                    return true;
                }

                info = (FILE_FULL_DIR_INFO*)((byte*)info + info->NextEntryOffset);
            }
        }
    }
}
