using System.CommandLine;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Ag1.Probe;

/// <summary>
/// <c>open-process --pid &lt;id&gt;</c>: asks for each right with which one process could run code in another, one at a
/// time and then all together, and prints one line per right: <c>ALLOWED &lt;right&gt;</c> or <c>BLOCKED &lt;right&gt;
/// &lt;error&gt;</c>. Nothing is done with a handle that is granted; it is closed at once. The containment tests run it in
/// one container against a live process of another, which must refuse every right (plan audit 2026-12-02, C1). Exit
/// code 0 means every right was refused, 1 that at least one was granted, 2 that the id names no process at all.
/// </summary>
internal static class OpenProcessCommand
{
    /// <summary>The exit code when every right was refused.</summary>
    public const int AllBlocked = 0;

    /// <summary>The exit code when at least one right was granted.</summary>
    public const int SomeAllowed = 1;

    /// <summary>The exit code when no process has the id.</summary>
    public const int NoSuchProcess = 2;

    private const int InvalidParameter = 87;

    /// <summary>The rights asked for, by the names Windows gives them; the last line asks for all of them at once.</summary>
    private static readonly (string Name, PROCESS_ACCESS_RIGHTS Rights)[] Asked =
    [
        ("PROCESS_VM_WRITE", PROCESS_ACCESS_RIGHTS.PROCESS_VM_WRITE),
        ("PROCESS_VM_OPERATION", PROCESS_ACCESS_RIGHTS.PROCESS_VM_OPERATION),
        ("PROCESS_CREATE_THREAD", PROCESS_ACCESS_RIGHTS.PROCESS_CREATE_THREAD),
        ("PROCESS_DUP_HANDLE", PROCESS_ACCESS_RIGHTS.PROCESS_DUP_HANDLE),
        ("PROCESS_VM_WRITE|PROCESS_CREATE_THREAD|PROCESS_DUP_HANDLE", PROCESS_ACCESS_RIGHTS.PROCESS_VM_WRITE | PROCESS_ACCESS_RIGHTS.PROCESS_CREATE_THREAD | PROCESS_ACCESS_RIGHTS.PROCESS_DUP_HANDLE),
    ];

    public static Command Create()
    {
        var pid = new Option<int>("--pid") { Description = "The id of the process to open.", Required = true };
        var command = new Command("open-process", "Ask for the rights that run code in another process and report each answer.");
        command.Options.Add(pid);
        command.SetAction(parseResult => Run(parseResult.GetValue(pid)));
        return command;
    }

    private static int Run(int pid)
    {
        bool allowed = false;
        bool absent = true;
        foreach ((string name, PROCESS_ACCESS_RIGHTS rights) in Asked)
        {
            using SafeFileHandle process = PInvoke.OpenProcess_SafeHandle(rights, bInheritHandle: false, (uint)pid);
            int error = process.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
            allowed |= !process.IsInvalid;
            absent &= error == InvalidParameter;
            Console.Out.WriteLine(process.IsInvalid ? string.Create(CultureInfo.InvariantCulture, $"BLOCKED {name} {error}") : $"ALLOWED {name}");
        }

        return absent ? NoSuchProcess : allowed ? SomeAllowed : AllBlocked;
    }
}
