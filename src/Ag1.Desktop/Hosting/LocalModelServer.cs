using System.ComponentModel;
using System.Runtime.InteropServices;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Ag1.Desktop.Hosting;

/// <summary>
/// The local model server's process (plan revisions 139 and 142): the person's own <c>local-server.txt</c>, started hidden, its
/// output written to <see cref="LogName"/> beside it, and put in a job (<see cref="LocalServerOwner"/>) that ends it with the desktop, or,
/// with "Keep the model server running when AG1 closes" on (2026-12-13), lets it run on for the next start; where Windows refuses the job,
/// the desktop ends it itself when it closes. It is the person's program, started on their choice, not a model-directed process: it
/// is not contained, and the desktop never talks to it itself. When and how long to wait is <c>LocalModelStarter</c>'s. A backend's own
/// command may be a launcher that exits once the server it started answers: the job outlives the launcher, so that server stays in it and
/// still ends with the desktop; the job is let go only when the next server is started or the desktop closes. A server an earlier run kept
/// is taken back as the window starts.
/// </summary>
internal sealed class LocalModelServer : IDisposable
{
    /// <summary>The server's output, beside its settings.</summary>
    public const string LogName = LocalModelStarter.LogName;

    /// <summary>The window's server, the one its composer starts (set as the composer is made).</summary>
    private static LocalModelServer? _last;

    /// <summary>The desktop's preferences, whose <see cref="DisplayPreferences.KeepServer"/> the window's server follows.</summary>
    private static DisplayPreferences? _preferences;

    private readonly LocalModelStarter _starter;
    private readonly LocalServerOwner _owner;
    private bool _contained;
    private SafeProcessHandle? _process;
    private string? _log;
    private uint? _exitCode;

    public LocalModelServer()
    {
        _owner = new LocalServerOwner(Path.Combine(SingleInstance.DataDirectory(), "desktop"), _preferences?.KeepServer == true);
        _ = _owner.Adopt();
        _starter = new(Start, Stopped, Alive, () => _exitCode)
        {
            Planned = cancellationToken => Plans?.Invoke(cancellationToken) ?? Task.FromResult<LocalLaunchPlan?>(null),
            Answered = _owner.Note,
        };
        _last = this;
    }

    /// <summary>
    /// Follows the owner's "Keep the model server running when AG1 closes" in <paramref name="preferences"/>: set by the app before the
    /// window is made, and held at once for a server already running whenever it changes.
    /// </summary>
    public static void Follow(DisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (_preferences is { } old)
        {
            old.PropertyChanged -= OnPreferenceChanged;
        }

        _preferences = preferences;
        preferences.PropertyChanged += OnPreferenceChanged;
        if (_last is { } server)
        {
            server._owner.Keep = preferences.KeepServer;
        }
    }

    /// <summary>Whose server runs: one AG1 started (this run or a kept one), one found answering that AG1 did not start, or none.</summary>
    public static LocalServerState State => _last is not { } server
        ? LocalServerState.None
        : server._owner.IsRunning ? LocalServerState.Started : server._starter.Found ? LocalServerState.Outside : LocalServerState.None;

    /// <summary>Stops the server AG1 started, now, and nothing else; true when one was running.</summary>
    public static bool StopStarted()
    {
        if (_last is not { } server)
        {
            return false;
        }

        bool stopped = server._owner.Stop();
        if (!server._contained && server._process is { IsInvalid: false } loose)
        {
            stopped |= PInvoke.TerminateProcess((HANDLE)loose.DangerousGetHandle(), 0);
        }

        server._process?.Dispose();
        (server._process, server._contained) = (null, false);
        server._starter.Forget();
        return stopped;
    }

    private static void OnPreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(DisplayPreferences.KeepServer), StringComparison.Ordinal) && sender is DisplayPreferences preferences && _last is { } server)
        {
            server._owner.Keep = preferences.KeepServer;
        }
    }

    /// <summary>
    /// What the server the desktop started runs now, while it runs (D-P8-97); null when the desktop started none from the settings of
    /// Models → Local models, or it ended. Models → Local models says it when another model is chosen to start.
    /// </summary>
    public static LocalLaunchPlan? Running => _last?._starter.Running;

    /// <summary>
    /// The plan to start the server from the settings of Models → Local models, on the window's connection of now (set by the app as it
    /// connects); none falls back to <c>local-server.txt</c>.
    /// </summary>
    public static Func<CancellationToken, Task<LocalLaunchPlan?>>? Plans { get; set; }

    /// <summary>When and how long to start and wait, over this process's start and stop.</summary>
    public LocalModelStarter Starter => _starter;

    /// <summary>Starts the server when it does not answer and waits for it (<see cref="LocalModelStarter"/>).</summary>
    public Task<string?> EnsureAsync(string desktopDirectory, Func<CancellationToken, Task<bool>> answers, TimeProvider time, CancellationToken cancellationToken) =>
        _starter.EnsureAsync(desktopDirectory, answers, time, cancellationToken);

    public void Dispose()
    {
        // The job ends the server with it unless the owner keeps it; without a job the desktop ends it itself unless kept.
        if (!_contained && !_owner.Keep && _process is { IsInvalid: false } process)
        {
            _ = PInvoke.TerminateProcess((HANDLE)process.DangerousGetHandle(), 0);
        }

        _process?.Dispose();
        _owner.Dispose();
        _process = null;
        if (ReferenceEquals(_last, this))
        {
            _last = null;
        }
    }

    /// <summary>Whether the started server still runs; asking leaves its end for <see cref="Stopped"/> to report.</summary>
    private bool Alive() => _process is { IsInvalid: false } process && PInvoke.WaitForSingleObject((HANDLE)process.DangerousGetHandle(), 0) != WAIT_EVENT.WAIT_OBJECT_0;

    /// <summary>Why the started server is no longer running, from its exit code and the last lines it wrote; null while it runs.</summary>
    private unsafe string? Stopped()
    {
        if (_process is not { IsInvalid: false } process || PInvoke.WaitForSingleObject((HANDLE)process.DangerousGetHandle(), 0) != WAIT_EVENT.WAIT_OBJECT_0)
        {
            return null;
        }

        uint code;
        bool known = PInvoke.GetExitCodeProcess((HANDLE)process.DangerousGetHandle(), &code);
        _exitCode = known ? code : null;
        string exit = known ? ExitWords(code) : "exit code unknown";
        _process.Dispose();
        _process = null;

        // The job is kept: a launcher's server runs on in it and must still end with the desktop.
        return exit + (_log is null ? "." : ". Its last lines: " + Tail(_log));
    }

    /// <summary>An exit code in words where Windows' own codes say something a person can act on; the code itself otherwise.</summary>
    private static string ExitWords(uint code) => code switch
    {
        0xC0000135 => "a file it needs is missing next to it (exit code 0xC0000135)",
        0xC000001D => "this processor cannot run this build (exit code 0xC000001D)",
        0xC0000005 => "it crashed (exit code 0xC0000005)",
        >= 0x80000000 => "exit code 0x" + code.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
        _ => "exit code " + code.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    private static string Tail(string log)
    {
        try
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            string[] lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string[] errors = [.. lines.Where(static line => line.Contains(" E ", StringComparison.Ordinal) || line.Contains("error", StringComparison.OrdinalIgnoreCase))];
            return string.Join(" / ", (errors.Length > 0 ? errors : lines).TakeLast(3));
        }
        catch (IOException)
        {
            return "(the log could not be read)";
        }
    }

    private unsafe string? Start(string executable, string arguments, string desktopDirectory)
    {
        // What the last start left in its job (a launcher's server that no longer answers) ends with it as the next is taken.
        _process?.Dispose();
        (_process, _exitCode, _contained) = (null, null, false);
        _log = Path.Combine(desktopDirectory, LogName);
        using SafeFileHandle output = File.OpenHandle(_log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        _ = PInvoke.SetHandleInformation(output, (uint)HANDLE_FLAGS.HANDLE_FLAG_INHERIT, HANDLE_FLAGS.HANDLE_FLAG_INHERIT);
        char[] commandLine = [.. "\"" + executable + "\" " + arguments, '\0'];

        // The server inherits the log's handle and nothing else (audit 2026-12-02, P15): a handle list names the one handle, where
        // inheriting alone would hand it every inheritable handle the desktop holds.
        nuint size = 0;
        _ = PInvoke.InitializeProcThreadAttributeList(default, 1, ref size);
        void* memory = NativeMemory.AllocZeroed(size);
        try
        {
            var attributes = new LPPROC_THREAD_ATTRIBUTE_LIST(memory);
            if (!PInvoke.InitializeProcThreadAttributeList(attributes, 1, ref size))
            {
                return $"The local model server could not be started from {executable} (Windows error {Marshal.GetLastPInvokeError()}).";
            }

            try
            {
                HANDLE inherited = (HANDLE)output.DangerousGetHandle();
                return PInvoke.UpdateProcThreadAttribute(attributes, 0, PInvoke.PROC_THREAD_ATTRIBUTE_HANDLE_LIST, &inherited, (nuint)sizeof(HANDLE), null, null)
                    ? Create(executable, commandLine, inherited, attributes)
                    : $"The local model server could not be started from {executable} (Windows error {Marshal.GetLastPInvokeError()}).";
            }
            finally
            {
                PInvoke.DeleteProcThreadAttributeList(attributes);
            }
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    /// <summary>Creates the server, suspended until it is in its job, with <paramref name="output"/> as its output and its only inherited handle.</summary>
    private unsafe string? Create(string executable, char[] commandLine, HANDLE output, LPPROC_THREAD_ATTRIBUTE_LIST attributes)
    {
        STARTUPINFOEXW startup = default;
        startup.StartupInfo.cb = (uint)sizeof(STARTUPINFOEXW);
        startup.StartupInfo.dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES;
        startup.StartupInfo.hStdOutput = output;
        startup.StartupInfo.hStdError = output;
        startup.lpAttributeList = attributes;
        PROCESS_CREATION_FLAGS flags = PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW | PROCESS_CREATION_FLAGS.CREATE_SUSPENDED | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT | PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT;
        PROCESS_INFORMATION process;
        BOOL created;
        fixed (char* application = executable)
        fixed (char* line = commandLine)
        fixed (char* directory = Path.GetDirectoryName(executable))
        {
            created = PInvoke.CreateProcess(application, line, null, null, true, flags, null, directory, (STARTUPINFOW*)&startup, &process);
        }

        if (!created)
        {
            return $"The local model server could not be started from {executable} (Windows error {Marshal.GetLastPInvokeError()}).";
        }

        _process = new SafeProcessHandle(process.hProcess, ownsHandle: true);
        _contained = _owner.Take(process.hProcess);
        _ = PInvoke.ResumeThread(process.hThread);
        PInvoke.CloseHandle(process.hThread);
        return null;
    }
}
