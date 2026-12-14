using System.Diagnostics;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>Questions about processes by id, asked from outside any container.</summary>
internal static class Processes
{
    /// <summary>Whether a process with this id is running right now.</summary>
    public static bool IsAlive(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Waits for the process itself to end, at most <paramref name="limit"/>; true when it is gone.</summary>
    public static bool WaitUntilGone(int pid, TimeSpan limit)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.WaitForExit(limit);
        }
        catch (ArgumentException)
        {
            // No process has this id: it is gone already.
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
