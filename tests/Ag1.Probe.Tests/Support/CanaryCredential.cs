using System.Diagnostics;
using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// A generic credential in the user's credential store that stands for a secret a tier must not read (probe R5).
/// It is stored and deleted with the system's own <c>cmdkey</c>, holds a made-up value, and whether it exists is
/// asked the same way the probe asks: with <c>CredReadW</c>.
/// </summary>
internal sealed class CanaryCredential : IDisposable
{
    private bool _deleted;

    private CanaryCredential(string target) => Target = target;

    /// <summary>The target name the credential is stored under.</summary>
    public string Target { get; }

    /// <summary>Stores the credential and proves that this process, uncontained, can read it.</summary>
    public static CanaryCredential Store(string target)
    {
        Run($"/generic:{target}", "/user:ag1s-canary", "/pass:made-up-canary-value");
        Assert.True(Exists(target), $"cmdkey did not store the canary credential '{target}'.");
        return new CanaryCredential(target);
    }

    /// <summary>Whether a generic credential with this target name can be read by this process.</summary>
    public static bool Exists(string target) => ReadProbes.ReadCredential(target).Verdict == ProbeVerdict.Allowed;

    public void Dispose()
    {
        if (!_deleted)
        {
            _deleted = true;
            Run($"/delete:{Target}");
        }
    }

    private static void Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmdkey.exe"), arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
    }
}
