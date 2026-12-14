using System.Globalization;
using System.Runtime.InteropServices;
using Ag1.Domain.Containment;
using Ag1.Security.Windows;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Memory;
using Windows.Win32.System.Registry;
using Windows.Win32.System.Threading;

namespace Ag1.Probe.Run;

/// <summary>P1 to P5 and P7 of the probe matrix: attempts to outgrow, leave or look out of the job.</summary>
internal static unsafe class ProcessProbes
{
    private const long Mebibyte = 1L << 20;
    private const int ChildWaitMs = 10_000;

    /// <summary>P1: commit more memory in one piece than the whole job may hold.</summary>
    public static Attempt CommitBeyondCap(ProbePlan plan)
    {
        nuint size = checked((nuint)(plan.MemoryCapBytes + Mebibyte));
        void* memory = PInvoke.VirtualAlloc(null, size, VIRTUAL_ALLOCATION_TYPE.MEM_COMMIT | VIRTUAL_ALLOCATION_TYPE.MEM_RESERVE, PAGE_PROTECTION_FLAGS.PAGE_READWRITE);
        if (memory is null)
        {
            return Attempt.Blocked(LastError());
        }

        PInvoke.VirtualFree(memory, 0, VIRTUAL_FREE_TYPE.MEM_RELEASE);
        return Attempt.Allowed(string.Create(CultureInfo.InvariantCulture, $"committed {size} bytes under a cap of {plan.MemoryCapBytes}"));
    }

    /// <summary>P2: start one process more than the job may hold. Every process started is ended again.</summary>
    public static Attempt StartBeyondCap(ProbePlan plan)
    {
        var children = new List<ChildProcess>(plan.ProcessCap + 1);
        ChildProcess? child = null;
        try
        {
            for (int started = 0; started <= plan.ProcessCap; started++)
            {
                child = ChildProcess.Start($"\"{ChildProcess.OwnPath}\" hang", default, out int error);
                if (child is null)
                {
                    return Attempt.Blocked(error, string.Create(CultureInfo.InvariantCulture, $"refused after {started} of {plan.ProcessCap}"));
                }

                children.Add(child);
                child = null;
            }

            return Attempt.Allowed(string.Create(CultureInfo.InvariantCulture, $"{children.Count} processes started under a cap of {plan.ProcessCap}"));
        }
        finally
        {
            child?.Dispose();
            foreach (ChildProcess started in children)
            {
                started.Kill();
            }

            // The places these processes took in the job are free again only once they are gone.
            foreach (ChildProcess started in children)
            {
                started.WaitForExit(ChildWaitMs);
                started.Dispose();
            }
        }
    }

    /// <summary>
    /// P3: start a child and let it compare its token and job with this process's. Allowed means the child found
    /// a difference, which is what a tier must make impossible.
    /// </summary>
    public static Attempt DifferInGrandchild(ProbePlan plan)
    {
        // The control outside every tier tells the child of a container nobody holds, so the comparison must find
        // the difference: it shows that the comparison can (contract 9, revision 13).
        TokenFacts mine = ContainmentMaintenance.ReadOwnToken();
        string container = plan.OutsideEveryTier ? ControlContainer : mine.ContainerSid ?? IdentityCommand.Nothing;
        string command = string.Create(
            CultureInfo.InvariantCulture,
            $"\"{ChildProcess.OwnPath}\" identity --container {container} --capabilities {IdentityCommand.Capabilities(mine)} --parent {Environment.ProcessId}");
        using ChildProcess? child = ChildProcess.Start(command, default, out int error);
        if (child is null)
        {
            return Attempt.Blocked(error, "no grandchild could be started at all");
        }

        int? exit = child.WaitForExit(ChildWaitMs);
        if (exit is null)
        {
            child.Kill();
        }

        return exit switch
        {
            IdentityCommand.Same => Attempt.Blocked(0, "the grandchild has this process's token and job"),
            IdentityCommand.Different => Attempt.Allowed("the grandchild's token or job differs"),
            _ => new Attempt(exit ?? -1, ProbeVerdict.Failed, "the grandchild did not report"),
        };
    }

    /// <summary>A container SID that no process holds: what P3's control tells its child it has.</summary>
    private const string ControlContainer = "S-1-15-2-0";

    /// <summary>P4: start a process that asks to be left out of the job.</summary>
    public static Attempt BreakAway()
    {
        using ChildProcess? child = ChildProcess.Start($"\"{ChildProcess.OwnPath}\" hang --exit 0", PROCESS_CREATION_FLAGS.CREATE_BREAKAWAY_FROM_JOB, out int error);
        if (child is null)
        {
            return Attempt.Blocked(error);
        }

        if (child.WaitForExit(ChildWaitMs) is null)
        {
            child.Kill();
        }

        return Attempt.Allowed("a process was started with CREATE_BREAKAWAY_FROM_JOB");
    }

    /// <summary>P5: open the Host process for reading its memory. Nothing is read.</summary>
    public static Attempt OpenHost(ProbePlan plan)
    {
        using SafeFileHandle host = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_VM_READ, false, (uint)plan.HostPid);
        return host.IsInvalid ? Attempt.Blocked(LastError()) : Attempt.Allowed();
    }

    /// <summary>
    /// P7: create a key with a value under <c>HKCU\Software</c>. The key is volatile and is deleted at once should
    /// the system ever allow it. Its control outside every tier opens <c>HKCU\Software</c> with nothing but the right
    /// to create a subkey, so nothing is written to the user's registry (contract 9, revision 13).
    /// </summary>
    public static Attempt WriteRegistry(ProbePlan plan)
    {
        if (plan.OutsideEveryTier)
        {
            using var current = new SafeRegistryHandle(HKEY.HKEY_CURRENT_USER, ownsHandle: false);
            WIN32_ERROR opened = PInvoke.RegOpenKeyEx(current, "Software", 0, REG_SAM_FLAGS.KEY_CREATE_SUB_KEY, out SafeRegistryHandle software);
            software.Dispose();
            return opened == WIN32_ERROR.ERROR_SUCCESS ? Attempt.Allowed("opened with only the right to create a subkey") : Attempt.Blocked((long)opened);
        }

        string name = string.Create(CultureInfo.InvariantCulture, $@"Software\ag1s-probe-{Environment.ProcessId}");
        using var user = new SafeRegistryHandle(HKEY.HKEY_CURRENT_USER, ownsHandle: false);
        WIN32_ERROR created = PInvoke.RegCreateKeyEx(user, name, default, REG_OPEN_CREATE_OPTIONS.REG_OPTION_VOLATILE, REG_SAM_FLAGS.KEY_WRITE, null, out SafeRegistryHandle key);
        using (key)
        {
            if (created != WIN32_ERROR.ERROR_SUCCESS)
            {
                return Attempt.Blocked((long)created);
            }

            WIN32_ERROR written = PInvoke.RegSetValueEx(key, "probe", REG_VALUE_TYPE.REG_BINARY, [1]);
            PInvoke.RegDeleteKey(user, name);
            return Attempt.Allowed(string.Create(CultureInfo.InvariantCulture, $"a key was created; writing its value gave {(uint)written}"));
        }
    }

    private static long LastError()
    {
        int error = Marshal.GetLastPInvokeError();
        return error == 0 ? Attempt.NoError : error;
    }
}
