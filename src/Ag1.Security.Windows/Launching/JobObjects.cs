using System.Runtime.InteropServices;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.System.JobObjects;

namespace Ag1.Security.Windows.Launching;

/// <summary>Job Object calls: create, set the three kinds of limit, query them back, account, terminate.</summary>
internal static class JobObjects
{
    private const uint TerminatedExitCode = 0xA61DEAD;

    public static SafeFileHandle Create()
    {
        SafeFileHandle job = PInvoke.CreateJobObject(lpJobAttributes: null, lpName: null);
        if (!job.IsInvalid)
        {
            return job;
        }

        ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentSetupFailed, "CreateJobObject");
        job.Dispose();
        throw failure;
    }

    /// <summary>Makes the job end every process in it when its last handle is closed (plan revision 51, J3).</summary>
    public static void KillOnClose(SafeFileHandle job)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended = default;
        extended.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        Set(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, extended);
    }

    public static void SetLimits(SafeFileHandle job, JobLimits limits)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended = default;
        extended.BasicLimitInformation.LimitFlags = (JOB_OBJECT_LIMIT)limits.LimitFlags;
        extended.BasicLimitInformation.ActiveProcessLimit = (uint)limits.ActiveProcesses;
        extended.JobMemoryLimit = (nuint)limits.JobMemoryBytes;
        Set(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, extended);

        var ui = new JOBOBJECT_BASIC_UI_RESTRICTIONS { UIRestrictionsClass = (JOB_OBJECT_UILIMIT)limits.UiRestrictions };
        Set(job, JOBOBJECTINFOCLASS.JobObjectBasicUIRestrictions, ui);

        JOBOBJECT_CPU_RATE_CONTROL_INFORMATION cpu = default;
        cpu.ControlFlags = (JOB_OBJECT_CPU_RATE_CONTROL)limits.CpuRateFlags;
        cpu.Anonymous.CpuRate = (uint)limits.CpuRate;
        Set(job, JOBOBJECTINFOCLASS.JobObjectCpuRateControlInformation, cpu);
    }

    /// <summary>
    /// Sets the limit flags, the job-wide memory limit and the active-process limit, and nothing else: a job nested in a
    /// contained job has its user-interface and CPU limits from the jobs it is nested in (audit 2026-12-02, C6).
    /// </summary>
    public static void SetExtendedLimits(SafeFileHandle job, ExtendedLimits limits)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended = default;
        extended.BasicLimitInformation.LimitFlags = (JOB_OBJECT_LIMIT)limits.Flags;
        extended.BasicLimitInformation.ActiveProcessLimit = (uint)limits.ActiveProcesses;
        extended.JobMemoryLimit = (nuint)limits.JobMemoryBytes;
        Set(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, extended);
    }

    /// <summary>
    /// The limit flags, the job-wide memory limit and the active-process limit of <paramref name="job"/>, or of the job this
    /// process is in when it is null; a limit whose flag is not set reads as 0.
    /// </summary>
    public static ExtendedLimits QueryExtendedLimits(SafeFileHandle? job)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended = default;
        if (!PInvoke.QueryInformationJobObject(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, MemoryMarshal.AsBytes(new Span<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(ref extended))))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "QueryInformationJobObject(JobObjectExtendedLimitInformation)");
        }

        uint flags = (uint)extended.BasicLimitInformation.LimitFlags;
        return new ExtendedLimits(
            flags,
            (flags & ExtendedLimits.JobMemory) != 0 ? (long)extended.JobMemoryLimit : 0,
            (flags & ExtendedLimits.ActiveProcess) != 0 ? (int)extended.BasicLimitInformation.ActiveProcessLimit : 0);
    }

    public static JobLimits QueryLimits(SafeFileHandle job)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended = Query<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation);
        JOBOBJECT_BASIC_UI_RESTRICTIONS ui = Query<JOBOBJECT_BASIC_UI_RESTRICTIONS>(job, JOBOBJECTINFOCLASS.JobObjectBasicUIRestrictions);
        JOBOBJECT_CPU_RATE_CONTROL_INFORMATION cpu = Query<JOBOBJECT_CPU_RATE_CONTROL_INFORMATION>(job, JOBOBJECTINFOCLASS.JobObjectCpuRateControlInformation);
        return new JobLimits(
            (uint)extended.BasicLimitInformation.LimitFlags,
            (long)extended.JobMemoryLimit,
            (int)extended.BasicLimitInformation.ActiveProcessLimit,
            (uint)ui.UIRestrictionsClass,
            (uint)cpu.ControlFlags,
            (int)cpu.Anonymous.CpuRate);
    }

    public static JobAccounting QueryAccounting(SafeFileHandle job)
    {
        JOBOBJECT_BASIC_AND_IO_ACCOUNTING_INFORMATION accounting = Query<JOBOBJECT_BASIC_AND_IO_ACCOUNTING_INFORMATION>(job, JOBOBJECTINFOCLASS.JobObjectBasicAndIoAccountingInformation);
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended = Query<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation);
        return new JobAccounting((long)extended.PeakJobMemoryUsed, (int)accounting.BasicInfo.TotalProcesses, (int)accounting.BasicInfo.ActiveProcesses);
    }

    /// <summary>
    /// Puts a running process into a job. Only the probe matrix's controls use it, to run the probe outside every
    /// tier inside a job of the test's own (contract 9, revision 13); the launcher creates its processes in their job.
    /// </summary>
    public static void Assign(SafeFileHandle job, SafeHandle process)
    {
        if (!PInvoke.AssignProcessToJobObject(job, process))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "AssignProcessToJobObject");
        }
    }

    public static void Terminate(SafeFileHandle job)
    {
        if (!PInvoke.TerminateJobObject(job, TerminatedExitCode))
        {
            throw Win32.Failure(ErrorCodes.ContainmentCleanupFailed, "TerminateJobObject");
        }
    }

    private static void Set<T>(SafeFileHandle job, JOBOBJECTINFOCLASS informationClass, in T value)
        where T : unmanaged
    {
        if (!PInvoke.SetInformationJobObject(job, informationClass, MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value))))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, $"SetInformationJobObject({informationClass})");
        }
    }

    private static T Query<T>(SafeFileHandle job, JOBOBJECTINFOCLASS informationClass)
        where T : unmanaged
    {
        T value = default;
        if (!PInvoke.QueryInformationJobObject(job, informationClass, MemoryMarshal.AsBytes(new Span<T>(ref value))))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, $"QueryInformationJobObject({informationClass})");
        }

        return value;
    }
}
