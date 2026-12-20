using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.JobObjects;
using Windows.Win32.System.Threading;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// A command started by a process that is itself contained, such as the tool host starting a shell
/// (design spec P3.4 contract 8). The child inherits the caller's token and runs in a job nested in the caller's,
/// so it is at least as contained as the caller, and the caller keeps a reserve of the job's memory and processes that
/// no command can take (audit 2026-12-02, C6). It inherits two handles and no others: an empty input and the pipe its
/// output is read from. In particular it never inherits the caller's own standard handles, which carry the channel to
/// the Host.
/// </summary>
public sealed unsafe class ChildCommand : IDisposable
{
    private const uint TerminatedExitCode = 0xA61DEAD;

    // JOBOBJECT_BASIC_PROCESS_ID_LIST on x64, the only architecture the product is built for: two 32-bit counts,
    // then one 64-bit id per process.
    private const int CountOffset = sizeof(uint);
    private const int IdsOffset = 2 * sizeof(uint);
    private const int MostProcesses = 1_024;
    private const int MaxImagePath = 32_768;

    // The job objects of the commands started in one of their own (plan revision 51, J3), which the end-of-call sweep
    // spares: a background job outlives the call that started it.
    private static readonly ConcurrentDictionary<nint, SafeFileHandle> OwnJobs = new();

    private readonly SafeFileHandle _process;
    private readonly AnonymousPipeServerStream _output;
    private readonly SafeFileHandle? _job;

    private ChildCommand(SafeFileHandle process, AnonymousPipeServerStream output, int processId, SafeFileHandle? job)
    {
        _process = process;
        _output = output;
        ProcessId = processId;
        _job = job;
    }

    /// <summary>The child's process id.</summary>
    public int ProcessId { get; }

    /// <summary>
    /// The child's standard output and standard error, merged in the order they were written. It ends when the
    /// child and every descendant that inherited it have exited.
    /// </summary>
    public Stream Output => _output;

    /// <summary>
    /// The only variables a command may be given besides the environment it inherits (plan revision 49, E3): what
    /// keeps <c>git.exe</c> from reading the system's and the user's configuration and from asking for credentials; and
    /// (2026-12-10) the path of the file in the tool host's own temporary folder that a contained command's Node processes
    /// record a refused child process in, which grants nothing.
    /// </summary>
    public static readonly IReadOnlySet<string> AllowedVariables = new HashSet<string>(StringComparer.Ordinal) { "GIT_CONFIG_NOSYSTEM", "GIT_CONFIG_GLOBAL", "GIT_TERMINAL_PROMPT", "AG1S_NODE_REFUSALS" };

    /// <summary>
    /// Starts a foreground call in a job of its own. Closing that job ends every descendant the call left behind,
    /// including when the caller itself has no enclosing job (the approved HostControl replay path).
    /// </summary>
    /// <exception cref="ContainmentException">The process could not be created.</exception>
    public static ChildCommand Start(string applicationPath, string commandLine, string currentDirectory) => StartInCallJob(applicationPath, commandLine, currentDirectory, variables: null);

    /// <summary>
    /// Starts <paramref name="applicationPath"/> with <paramref name="commandLine"/> in <paramref name="currentDirectory"/>,
    /// with the environment this process has and <paramref name="variables"/> set in it; every name must be one of
    /// <see cref="AllowedVariables"/>.
    /// </summary>
    /// <exception cref="ArgumentException">A variable is not one of <see cref="AllowedVariables"/>.</exception>
    /// <exception cref="ContainmentException">The process could not be created.</exception>
    public static ChildCommand Start(string applicationPath, string commandLine, string currentDirectory, IReadOnlyDictionary<string, string>? variables) =>
        StartInCallJob(applicationPath, commandLine, currentDirectory, variables);

    /// <summary>
    /// As <see cref="Start(string, string, string, IReadOnlyDictionary{string, string}?)"/>, with the file at <paramref name="inputPath"/> as
    /// the command's standard input in place of the empty input (GitHub stage 2: <c>git cat-file --batch</c> and <c>git index-pack --stdin</c>).
    /// </summary>
    /// <exception cref="ArgumentException">A variable is not one of <see cref="AllowedVariables"/>.</exception>
    /// <exception cref="ContainmentException">The process could not be created.</exception>
    public static ChildCommand Start(string applicationPath, string commandLine, string currentDirectory, IReadOnlyDictionary<string, string>? variables, string inputPath) =>
        StartInCallJob(applicationPath, commandLine, currentDirectory, variables, inputPath);

    /// <summary>
    /// Starts a command that outlives the call (plan revision 51, J3): created inside a job object of its own, nested in
    /// the commands' job, which ends its whole tree when it is terminated or disposed, and which
    /// <see cref="TerminateRestOfJob"/> spares.
    /// </summary>
    /// <exception cref="ContainmentException">The job object or the process could not be created.</exception>
    public static ChildCommand StartInOwnJob(string applicationPath, string commandLine, string currentDirectory)
    {
        SafeFileHandle job = JobObjects.Create();
        try
        {
            JobObjects.KillOnClose(job);
            ChildCommand command = Start(applicationPath, commandLine, currentDirectory, environment: null, job);
            OwnJobs[job.DangerousGetHandle()] = job;
            return command;
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creates the short-lived job for one foreground call. Unlike <see cref="StartInOwnJob"/>, this job is not
    /// exempt from a surrounding cleanup sweep: it cannot outlive the call that owns its handle.
    /// </summary>
    private static ChildCommand StartInCallJob(string applicationPath, string commandLine, string currentDirectory, IReadOnlyDictionary<string, string>? variables, string? inputPath = null)
    {
        SafeFileHandle? job = JobObjects.Create();
        try
        {
            JobObjects.KillOnClose(job);
            ChildCommand command = Start(applicationPath, commandLine, currentDirectory, variables is null ? null : EnvironmentWith(variables), job, inputPath);
            job = null; // Ownership moved to ChildCommand, whose Dispose closes the kill-on-close job.
            return command;
        }
        finally
        {
            job?.Dispose();
        }
    }

    // Some AppContainer tokens cannot open the NUL device. Only the default input can
    // be replaced. A requested file (for example an index-pack payload) must open or fail.
    private static SafeFileHandle? OpenInput(string? path)
    {
        try
        {
            return File.OpenHandle(path ?? "NUL", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Inheritable);
        }
        catch (UnauthorizedAccessException) when (path is null)
        {
            return null;
        }
    }

    private static ChildCommand Start(string applicationPath, string commandLine, string currentDirectory, string? environment, SafeFileHandle? job, string? inputPath = null)
    {
        AnonymousPipeServerStream? output = new(PipeDirection.In, HandleInheritability.Inheritable);
        SafeFileHandle? process = null;
        try
        {
            using SafeFileHandle? file = OpenInput(inputPath);
            // The handle list below includes only the reader. Closing the parent's writer as
            // Start returns gives the child EOF, even if it reads before executing the command.
            using var empty = file is null ? new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable) : null;
            using SafePipeHandle? reader = empty?.ClientSafePipeHandle;
            PROCESS_INFORMATION created = Create(applicationPath, commandLine, currentDirectory, file is null ? reader! : file, output.ClientSafePipeHandle, environment, job);
            PInvoke.CloseHandle(created.hThread);
            process = new SafeFileHandle((nint)created.hProcess.Value, ownsHandle: true);
            output.DisposeLocalCopyOfClientHandle();
            var command = new ChildCommand(process, output, (int)created.dwProcessId, job);
            process = null;
            output = null;
            return command;
        }
        finally
        {
            process?.Dispose();
            output?.Dispose();
        }
    }

    /// <summary>
    /// Ends every other process of the job this process is in: a command and whatever it started. Returns how
    /// many were ended; 0 when this process is in no job. Only a process that knows its job holds nothing but
    /// itself and its own children may call this.
    /// </summary>
    public static int TerminateRestOfJob()
    {
        uint own = PInvoke.GetCurrentProcessId();
        var opened = new List<(uint Id, SafeFileHandle Process)>();
        try
        {
            foreach (uint processId in JobProcessIds())
            {
                if (processId != own)
                {
                    opened.Add((processId, PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE | PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, bInheritHandle: false, processId)));
                }
            }

            // A process id can pass to an unrelated process once its owner has exited. An open handle keeps the
            // id from being given away, so an id that is still in the job now names the process that was opened.
            HashSet<uint> current = [.. JobProcessIds()];
            return opened.Count(member => !member.Process.IsInvalid && current.Contains(member.Id) && !InOwnJob(member.Process) && PInvoke.TerminateProcess(member.Process, TerminatedExitCode));
        }
        finally
        {
            foreach ((_, SafeFileHandle process) in opened)
            {
                process.Dispose();
            }
        }
    }
    /// <summary>Waits for the child to exit. Returns false when it has not within <paramref name="milliseconds"/>.</summary>
    public bool WaitForExit(int milliseconds) => PInvoke.WaitForSingleObject(_process, (uint)milliseconds) == WAIT_EVENT.WAIT_OBJECT_0;

    /// <summary>A task that completes when the child has exited.</summary>
    public Task WaitForExitAsync() => Task.Run(() => WaitForExit(-1));

    /// <summary>The child's exit code. Only meaningful once it has exited.</summary>
    public int ExitCode() =>
        PInvoke.GetExitCodeProcess(_process, out uint code)
            ? unchecked((int)code)
            : throw Win32.Failure(ErrorCodes.ContainmentCleanupFailed, "GetExitCodeProcess");

    /// <summary>
    /// Ends the child itself; its descendants are ended by <see cref="TerminateRestOfJob"/>. A command started in a job of
    /// its own is ended with its whole tree.
    /// </summary>
    public void Terminate()
    {
        if (_job is not null)
        {
            PInvoke.TerminateJobObject(_job, TerminatedExitCode);
        }
        else
        {
            PInvoke.TerminateProcess(_process, TerminatedExitCode);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_job is not null)
        {
            // Closing the last handle of its job object ends whatever is left of it.
            OwnJobs.TryRemove(_job.DangerousGetHandle(), out _);
            _job.Dispose();
        }

        _output.Dispose();
        _process.Dispose();
    }

    /// <summary>
    /// The file names of the programs still running in the command's job, such as <c>node.exe</c>, in the order the job lists
    /// them (2026-12-10: what a command stopped at its time limit was still doing). Empty for a command without a job of its
    /// own, and without the names of processes that ended or could not be read meanwhile.
    /// </summary>
    public IReadOnlyList<string> RunningPrograms()
    {
        if (_job is null)
        {
            return [];
        }

        var names = new List<string>();
        char[] path = new char[MaxImagePath];
        foreach (uint processId in JobProcessIds(_job))
        {
            using SafeFileHandle process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, bInheritHandle: false, processId);
            uint length = MaxImagePath;
            if (!process.IsInvalid && PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, ref length))
            {
                names.Add(Path.GetFileName(new string(path, 0, (int)length)));
            }
        }

        return names;
    }

    /// <summary>The ids of the processes in this process's job; none when it is in no job.</summary>
    private static uint[] JobProcessIds() => JobProcessIds(null);

    /// <summary>The ids of the processes in <paramref name="job"/>, or in this process's job when it is null; none when there is no such job.</summary>
    private static uint[] JobProcessIds(SafeHandle? job)
    {
        byte[] buffer = new byte[IdsOffset + (MostProcesses * sizeof(ulong))];
        if (!PInvoke.QueryInformationJobObject(job, JOBOBJECTINFOCLASS.JobObjectBasicProcessIdList, buffer))
        {
            return [];
        }

        int count = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(CountOffset)), MostProcesses);
        uint[] ids = new uint[count];
        for (int index = 0; index < count; index++)
        {
            ids[index] = (uint)BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(IdsOffset + (index * sizeof(ulong))));
        }

        return ids;
    }
    /// <summary>This process's environment with <paramref name="variables"/> set, as the block CreateProcess takes.</summary>
    private static string EnvironmentWith(IReadOnlyDictionary<string, string> variables)
    {
        if (variables.Keys.FirstOrDefault(name => !AllowedVariables.Contains(name)) is { } refused)
        {
            throw new ArgumentException($"The variable {refused} is not one a command may be given.", nameof(variables));
        }

        var block = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry inherited in Environment.GetEnvironmentVariables())
        {
            block[(string)inherited.Key] = (string?)inherited.Value ?? string.Empty;
        }

        foreach ((string name, string value) in variables)
        {
            block[name] = value;
        }

        return ChildEnvironmentBlock.Build(block);
    }

    /// <summary>Whether <paramref name="process"/> is in the job object of a command started in one of its own.</summary>
    private static bool InOwnJob(SafeFileHandle process) =>
        OwnJobs.Values.Any(job => PInvoke.IsProcessInJob(process, job, out BOOL inside) && inside);

    private static PROCESS_INFORMATION Create(string applicationPath, string commandLine, string currentDirectory, SafeHandle input, SafeHandle output, string? environment, SafeFileHandle? job)
    {
        HANDLE read = new(input.DangerousGetHandle());
        HANDLE write = new(output.DangerousGetHandle());
        using var attributes = new ProcThreadAttributes(2u);
        attributes.Add<HANDLE>(PInvoke.PROC_THREAD_ATTRIBUTE_HANDLE_LIST, [read, write]);

        // Every command runs in the commands' job, nested in this process's own, which leaves this process its reserve
        // (audit 2026-12-02, C6); a command of its own job runs in that job, nested in turn in the commands' job. The
        // process is put in the jobs in the order listed.
        HANDLE commands = new(CommandJob.Shared.DangerousGetHandle());
        attributes.Add<HANDLE>(PInvoke.PROC_THREAD_ATTRIBUTE_JOB_LIST, job is null ? [commands] : [commands, new HANDLE(job.DangerousGetHandle())]);

        STARTUPINFOEXW startup = default;
        startup.StartupInfo.cb = (uint)sizeof(STARTUPINFOEXW);
        startup.StartupInfo.dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES;
        startup.StartupInfo.hStdInput = read;
        startup.StartupInfo.hStdOutput = write;
        startup.StartupInfo.hStdError = write;
        startup.lpAttributeList = attributes.List;

        // The child gets a hidden console of its own. Inside a container a child that tries to share its parent's
        // console does not start (it ends with 0xC0000142), so there is nothing to share.
        // Let the Host service status and cancellation while a command fans out. Children launched without an
        // explicit priority inherit BelowNormal. Memory, process and lifetime limits still apply in the job.
        const PROCESS_CREATION_FLAGS Flags =
            PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT
            | PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW | PROCESS_CREATION_FLAGS.BELOW_NORMAL_PRIORITY_CLASS;
        char[] command = [.. commandLine, '\0'];
        PROCESS_INFORMATION created;
        BOOL ok;
        fixed (char* application = applicationPath)
        fixed (char* line = command)
        fixed (char* directory = currentDirectory)
        fixed (char* block = environment)
        {
            ok = PInvoke.CreateProcess(application, line, null, null, true, Flags, block, directory, (STARTUPINFOW*)&startup, &created);
        }

        if (ok)
        {
            return created;
        }

        int error = Marshal.GetLastPInvokeError();

        // Break-it pass, 2026-12-11: ERROR_DIRECTORY when the folder the command runs in was moved, renamed or removed while it was open.
        throw error == 267 && !Directory.Exists(currentDirectory)
            ? new ContainmentException(ErrorCodes.ContainmentSetupFailed, $"The command was not run: its folder '{currentDirectory}' is not there any more. The workspace was moved, renamed or removed while it was open; open it again from where it is now.")
            : Win32.Failure(ErrorCodes.ContainmentSetupFailed, "CreateProcessW", error);
    }
}
