using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// A Windows job holding the local model server AG1 started: the process it started and every process that one starts, a launcher's
/// server included (a process in a job cannot leave it). With the job's kill-on-close limit set, Windows ends them all when the job's
/// last handle closes, which is when AG1 closes or dies; without it they run on (<see cref="LocalServerOwner"/>). Also how a process is
/// known again: its id, the time it was created (to the 100 ns) and its program, read on an open handle, so an id passed on is never taken
/// for the process that had it.
/// </summary>
internal sealed partial class LocalServerJob : IDisposable
{
    /// <summary>The rights to put a process in a job, end it, read who it is, and wait on it.</summary>
    public const uint HoldRights = Terminate | SetQuota | QueryLimitedInformation | Synchronize;

    /// <summary>The right to read who a process is.</summary>
    public const uint QueryLimitedInformation = 0x1000;

    private const uint Terminate = 0x0001;
    private const uint SetQuota = 0x0100;
    private const uint Synchronize = 0x0010_0000;
    private const int BasicProcessIdList = 3;
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;
    private const int MostProcesses = 256;
    private const int MaxPath = 32_768;

    private readonly SafeFileHandle _handle;

    private LocalServerJob(SafeFileHandle handle) => _handle = handle;

    /// <summary>A new job that ends its processes when it closes unless <paramref name="keep"/>; null where Windows refuses one.</summary>
    public static LocalServerJob? Create(bool keep)
    {
        SafeFileHandle handle = CreateJobObjectW(0, null);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        var job = new LocalServerJob(handle);
        if (!job.Keep(keep))
        {
            job.Dispose();
            return null;
        }

        return job;
    }

    /// <summary>Whether the job's processes outlive its last handle: kill-on-close cleared, or set when not. False when Windows refused.</summary>
    public unsafe bool Keep(bool keep)
    {
        ExtendedLimits limits;
        if (!QueryInformationJobObject(_handle, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits), out _))
        {
            return false;
        }

        limits.LimitFlags = keep ? limits.LimitFlags & ~KillOnJobClose : limits.LimitFlags | KillOnJobClose;
        return SetInformationJobObject(_handle, ExtendedLimitInformation, &limits, (uint)sizeof(ExtendedLimits));
    }

    /// <summary>Puts the process into the job; false where Windows refuses (a job nested too deep, say).</summary>
    public bool Add(nint process) => AssignProcessToJobObject(_handle, process);

    /// <summary>Puts the process into the job; false where Windows refuses.</summary>
    public bool Add(SafeProcessHandle process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return Add(process.DangerousGetHandle());
    }

    /// <summary>The ids of the processes in the job now.</summary>
    public unsafe IReadOnlyList<uint> ProcessIds()
    {
        // JOBOBJECT_BASIC_PROCESS_ID_LIST: two counts, then the ids as pointer-sized numbers.
        nuint* list = stackalloc nuint[MostProcesses + 1];
        if (!QueryInformationJobObject(_handle, BasicProcessIdList, list, (uint)((MostProcesses + 1) * sizeof(nuint)), out _))
        {
            return [];
        }

        uint listed = ((uint*)list)[1];
        var ids = new uint[listed];
        for (int index = 0; index < listed; index++)
        {
            ids[index] = (uint)list[index + 1];
        }

        return ids;
    }

    /// <summary>Ends every process in the job now.</summary>
    public bool Stop() => TerminateJobObject(_handle, 1);

    public void Dispose() => _handle.Dispose();

    /// <summary>The process of <paramref name="id"/>, opened with <paramref name="rights"/>; an invalid handle when it cannot be.</summary>
    public static SafeProcessHandle Open(uint id, uint rights) => OpenProcess(rights, inherit: false, id);

    /// <summary>When the process was created, as a Windows file time; null when it cannot be read.</summary>
    public static long? CreatedAt(SafeProcessHandle process) =>
        GetProcessTimes(process, out long created, out _, out _, out _) ? created : null;

    /// <summary>The full path of the process's program; null when it cannot be read.</summary>
    public static unsafe string? ImageOf(SafeProcessHandle process)
    {
        char[] buffer = new char[MaxPath];
        uint length = MaxPath;
        fixed (char* name = buffer)
        {
            return QueryFullProcessImageNameW(process, 0, name, ref length) ? new string(buffer, 0, (int)length) : null;
        }
    }

    /// <summary>Whether the process still runs.</summary>
    public static bool Runs(SafeProcessHandle process) => !process.IsInvalid && WaitForSingleObject(process, 0) == WaitTimeout;

    /// <summary>Ends the process.</summary>
    public static bool End(SafeProcessHandle process) => TerminateProcess(process, 1);

    /// <summary>The id of the process; 0 when it cannot be read.</summary>
    public static uint IdOf(SafeProcessHandle process) => GetProcessId(process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetProcessId(SafeProcessHandle process);

    private const uint WaitTimeout = 0x102;

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateJobObjectW(nint attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(SafeFileHandle job, int informationClass, void* information, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryInformationJobObject(SafeFileHandle job, int informationClass, void* information, uint length, out uint returned);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, char* name, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c>, on a 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
