using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;

namespace Ag1.Host.ToolHosts;

/// <summary>
/// The interpreters <c>shell</c> may start: Windows PowerShell and cmd, at their fixed places in the system
/// directory (design spec P3.4 contract 8), and PowerShell 7 as <c>pwsh</c> when it is installed at its fixed place in
/// Program Files (audit T7). Each is pinned as §7.8 step 1 pins an executable, at every turn's admission (revision 19,
/// S-P3-12), and identified by its digest, volume serial, file id and size; the tool host runs an interpreter only while
/// the file it opens has all four.
/// </summary>
internal static class Interpreters
{
    public static IReadOnlyList<InterpreterIdentity> Resolve() =>
        Resolve(Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>The interpreters below <paramref name="system"/> and, for PowerShell 7, <paramref name="programFiles"/>.</summary>
    internal static IReadOnlyList<InterpreterIdentity> Resolve(string system, string programFiles)
    {
        var interpreters = new List<InterpreterIdentity>
        {
            Identify("powershell", Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe")),
            Identify("cmd", Path.Combine(system, "cmd.exe")),
        };

        // Only the machine-wide install: a per-user or Store copy is not at a fixed place an administrator controls.
        string pwsh = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
        if (programFiles.Length > 0 && File.Exists(pwsh))
        {
            interpreters.Add(Identify("pwsh", pwsh));
        }

        return interpreters;
    }

    private static InterpreterIdentity Identify(string shell, string path)
    {
        using PinnedExecutable pinned = PinnedExecutable.Pin(path);
        return new InterpreterIdentity(shell, pinned.Path, pinned.Sha256, pinned.VolumeSerial, pinned.FileIdHex, pinned.Size);
    }
}
