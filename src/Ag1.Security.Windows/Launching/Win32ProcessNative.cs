using System.Runtime.InteropServices;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace Ag1.Security.Windows.Launching;

/// <summary>The real operating-system calls of a contained launch.</summary>
internal sealed unsafe class Win32ProcessNative : IProcessNative
{
    private const PROCESS_CREATION_FLAGS CreationFlags =
        PROCESS_CREATION_FLAGS.CREATE_SUSPENDED
        | PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT
        | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT
        | PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW;

    /// <inheritdoc />
    public SafeFileHandle CreateJob() => JobObjects.Create();

    /// <inheritdoc />
    public void SetJobLimits(SafeFileHandle job, JobLimits limits) => JobObjects.SetLimits(job, limits);

    /// <inheritdoc />
    public JobLimits QueryJobLimits(SafeFileHandle job) => JobObjects.QueryLimits(job);

    /// <inheritdoc />
    public SuspendedProcess CreateSuspended(ProcessStart start)
    {
        using NativeCapabilities? capabilities = start.ContainerSid is null ? null : new NativeCapabilities(start.ContainerSid, start.CapabilitySids);
        using var attributes = new ProcThreadAttributes(capabilities is null ? 2u : 3u);
        if (capabilities is not null)
        {
            SECURITY_CAPABILITIES value = capabilities.Value;
            attributes.Add(PInvoke.PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, new ReadOnlySpan<SECURITY_CAPABILITIES>(in value));
        }

        HANDLE input = new(start.StandardInput.DangerousGetHandle());
        HANDLE output = new(start.StandardOutput.DangerousGetHandle());
        HANDLE error = new(start.StandardError.DangerousGetHandle());
        attributes.Add<HANDLE>(PInvoke.PROC_THREAD_ATTRIBUTE_JOB_LIST, [new HANDLE(start.Job.DangerousGetHandle())]);
        attributes.Add<HANDLE>(PInvoke.PROC_THREAD_ATTRIBUTE_HANDLE_LIST, [input, output, error]);

        STARTUPINFOEXW startup = default;
        startup.StartupInfo.cb = (uint)sizeof(STARTUPINFOEXW);
        startup.StartupInfo.dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES;
        startup.StartupInfo.hStdInput = input;
        startup.StartupInfo.hStdOutput = output;
        startup.StartupInfo.hStdError = error;
        startup.lpAttributeList = attributes.List;

        // The host-control tier has no AppContainer: it runs under the user's own token with every privilege removed.
        using SafeFileHandle? restricted = capabilities is null ? RestrictedUserToken() : null;

        // A container starts on the containers' own window station and desktop, never on the user's (audit 2026-12-02, C5). When
        // Windows is out of resources the launch fails; it never falls back to the user's desktop, which would undo that protection.
        string? desktop = capabilities is null ? null : ContainerDesktop.ForProcess().Name;
        PROCESS_INFORMATION created;
        fixed (char* named = desktop)
        {
            startup.StartupInfo.lpDesktop = named;
            created = Create(start, &startup, restricted);
        }

        return new SuspendedProcess(
            new SafeFileHandle((nint)created.hProcess.Value, ownsHandle: true),
            new SafeFileHandle((nint)created.hThread.Value, ownsHandle: true),
            (int)created.dwProcessId);
    }

    /// <inheritdoc />
    public TokenFacts QueryTokenFacts(SuspendedProcess process, SafeFileHandle job) => TokenReader.Read(process.Process, job);

    /// <inheritdoc />
    public void Resume(SuspendedProcess process)
    {
        if (PInvoke.ResumeThread(process.Thread) == uint.MaxValue)
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "ResumeThread");
        }
    }

    /// <inheritdoc />
    public void TerminateJob(SafeFileHandle job) => JobObjects.Terminate(job);

    /// <inheritdoc />
    public bool WaitForExit(SafeFileHandle process, int milliseconds) =>
        PInvoke.WaitForSingleObject(process, (uint)milliseconds) == WAIT_EVENT.WAIT_OBJECT_0;

    /// <inheritdoc />
    public int ExitCode(SafeFileHandle process) =>
        PInvoke.GetExitCodeProcess(process, out uint code)
            ? unchecked((int)code)
            : throw Win32.Failure(ErrorCodes.ContainmentCleanupFailed, "GetExitCodeProcess");

    /// <inheritdoc />
    public JobAccounting QueryAccounting(SafeFileHandle job) => JobObjects.QueryAccounting(job);

    private static PROCESS_INFORMATION Create(ProcessStart start, STARTUPINFOEXW* startup, SafeFileHandle? token)
    {
        char[] commandLine = [.. start.CommandLine, '\0'];
        PROCESS_INFORMATION created;
        BOOL ok;
        fixed (char* application = start.ApplicationPath)
        fixed (char* command = commandLine)
        fixed (char* environment = start.EnvironmentBlock)
        fixed (char* directory = start.CurrentDirectory)
        {
            ok = token is null
                ? PInvoke.CreateProcess(application, command, null, null, true, CreationFlags, environment, directory, (STARTUPINFOW*)startup, &created)
                : PInvoke.CreateProcessAsUser(new HANDLE(token.DangerousGetHandle()), application, command, null, null, true, CreationFlags, environment, directory, (STARTUPINFOW*)startup, &created);
        }

        if (ok)
        {
            return created;
        }

        int error = Marshal.GetLastPInvokeError();
        string function = token is null ? "CreateProcessW" : "CreateProcessAsUserW";
        throw SystemResources.IsTableFull(error, start.ContainerSid, Profiles.AppContainerTable.HasEntry)
            ? SystemResources.NoRoomForNewSandbox(function)
            : SystemResources.Failure(ErrorCodes.ContainmentSetupFailed, function, error);
    }

    private static SafeFileHandle RestrictedUserToken()
    {
        using SafeFileHandle self = PInvoke.GetCurrentProcess_SafeHandle();
        if (!PInvoke.OpenProcessToken(self, TOKEN_ACCESS_MASK.TOKEN_DUPLICATE | TOKEN_ACCESS_MASK.TOKEN_ASSIGN_PRIMARY | TOKEN_ACCESS_MASK.TOKEN_QUERY, out SafeFileHandle own))
        {
            ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentSetupFailed, "OpenProcessToken");
            own.Dispose();
            throw failure;
        }

        using (own)
        {
            if (PInvoke.CreateRestrictedToken(own, CREATE_RESTRICTED_TOKEN_FLAGS.DISABLE_MAX_PRIVILEGE, default, default, default, out SafeFileHandle restricted))
            {
                return restricted;
            }

            ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentSetupFailed, "CreateRestrictedToken");
            restricted.Dispose();
            throw failure;
        }
    }
}
