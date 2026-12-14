using System.Diagnostics;
using System.Globalization;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The control of probe P6's hook: the probe executable, started as an ordinary process outside every tier,
/// registers the same hook while the harness moves the pointer the same way.
/// </summary>
/// <param name="Registration">The status of the hook's registration; 0 when it succeeded.</param>
/// <param name="Events">How often the hook was called.</param>
/// <param name="Moves">How many pointer moves the harness made meanwhile.</param>
/// <param name="ExecutableSha256">The digest of the probe file the control ran (plan revision 13, row S-P2-12).</param>
internal sealed record HookControl(long Registration, int Events, int Moves, string ExecutableSha256)
{
    private const string WatchMs = "1200";

    /// <summary>Runs the control once.</summary>
    public static async Task<HookControl> RunAsync(CancellationToken cancellationToken)
    {
        string digest;
        await using (FileStream executable = File.OpenRead(ProbeToolchain.ProbePath))
        {
            digest = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(executable, cancellationToken));
        }

        var start = new ProcessStartInfo(ProbeToolchain.ProbePath, ["hookwatch", "--ms", WatchMs])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        using Process watcher = Process.Start(start)!;
        long registration = Number(await watcher.StandardOutput.ReadLineAsync(cancellationToken), "WATCHING ");
        int moves = PointerNudge.Make();
        int events = (int)Number((await watcher.StandardOutput.ReadToEndAsync(cancellationToken)).Trim(), "EVENTS ");
        await watcher.WaitForExitAsync(cancellationToken);
        return new HookControl(registration, events, moves, digest);
    }

    private static long Number(string? line, string label) =>
        line is not null && line.StartsWith(label, StringComparison.Ordinal) && long.TryParse(line.AsSpan(label.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            ? value
            : -1;
}
