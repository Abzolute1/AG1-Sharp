using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Probe.Run;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The controls of the probe matrix (contract 9, revisions 13, 14 and 16, row S-P2-08): the probe file the tiers run
/// is run outside every tier with <c>run --tier none</c>, given the rows to attempt, and uses each row's control form.
/// Two runs, each in a job of the test's own: every row but P8 in a job with kill-on-close and breakaway allowed and no
/// other limit, so P2's starts are not capped and P4 may leave it; and P8 alone in a job without kill-on-close, whose
/// handle the test closes and whose two processes must outlive that by 2 s, after which the test ends them.
/// </summary>
internal static class ControlRun
{
    /// <summary><c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c> and <c>JOB_OBJECT_LIMIT_BREAKAWAY_OK</c>.</summary>
    private const uint KillOnCloseBreakawayOk = 0x2000 | 0x0800;

    /// <summary>A CPU rate of 100 % of the machine, in hundredths of a percent.</summary>
    private const int WholeMachine = 10_000;

    /// <summary>How long a process of a tier may outlive its job handle (P8, line 1694).</summary>
    private const int SurvivalLimitMs = 2_000;

    /// <summary>The results limit of one run (contract 9, revision 14, Y2), the same as a tier's.</summary>
    private static readonly TimeSpan ResultsLimit = TimeSpan.FromSeconds(120);

    /// <summary>Runs the controls of <paramref name="ids"/> against the targets of <paramref name="plan"/>.</summary>
    public static async Task<IReadOnlyDictionary<string, ProbeResult>> RunAsync(ProbePlan plan, string scratch, IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        string[] rows = [.. ids.Where(static id => !string.Equals(id, ProbeCatalog.SurviveId, StringComparison.Ordinal))];
        var results = (await RunRowsAsync(plan with { Rows = rows }, scratch, cancellationToken)).ToDictionary(static result => result.Id, StringComparer.Ordinal);
        if (ids.Contains(ProbeCatalog.SurviveId, StringComparer.Ordinal))
        {
            results[ProbeCatalog.SurviveId] = await RunSurvivalAsync(plan with { Rows = [ProbeCatalog.SurviveId] }, scratch, cancellationToken);
        }

        return results;
    }

    private static async Task<IReadOnlyList<ProbeResult>> RunRowsAsync(ProbePlan plan, string scratch, CancellationToken cancellationToken)
    {
        // Windows refuses a CPU-rate setting without flags, so the job gets a hard cap of the whole machine: no limit.
        using SafeFileHandle job = JobObjects.Create();
        JobObjects.SetLimits(job, new JobLimits(KillOnCloseBreakawayOk, JobMemoryBytes: 0, ActiveProcesses: 0, UiRestrictions: 0, JobLimits.HardCpuCapFlags, CpuRate: WholeMachine));
        (string planFile, string output) = await WritePlanAsync(plan, scratch, "rows", cancellationToken);
        using Process probe = Start(planFile, output);
        JobObjects.Assign(job, probe.SafeHandle);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ResultsLimit);
        try
        {
            await probe.StandardOutput.ReadToEndAsync(limit.Token);
            await probe.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException late) when (!cancellationToken.IsCancellationRequested)
        {
            probe.Kill(entireProcessTree: true);
            throw new TimeoutException($"The control run did not end within {ResultsLimit.TotalSeconds:F0} s.", late);
        }

        return await ReadAsync(output, cancellationToken);
    }

    private static async Task<ProbeResult> RunSurvivalAsync(ProbePlan plan, string scratch, CancellationToken cancellationToken)
    {
        (string planFile, string output) = await WritePlanAsync(plan, scratch, "survival", cancellationToken);
        SafeFileHandle job = JobObjects.Create(); // no limits at all: closing its handle ends nothing
        using Process probe = Start(planFile, output);
        Process? companion = null;
        try
        {
            JobObjects.Assign(job, probe.SafeHandle);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(ResultsLimit);
            while (await probe.StandardOutput.ReadLineAsync(limit.Token) is { } line && !string.Equals(line, ProbeCatalog.SurviveId, StringComparison.Ordinal))
            {
                // Progress of the rows before P8; there are none in this run.
            }

            ProbeResult pending = (await ReadAsync(output, cancellationToken)).Single(static result => string.Equals(result.Id, ProbeCatalog.SurviveId, StringComparison.Ordinal));
            (int _, int companionPid) = TierRunner.Survivors(pending);
            companion = Process.GetProcessById(companionPid);
            job.Dispose();
            long closed = TimeProvider.System.GetTimestamp();
            bool gone = await GoneWithinLimitAsync(probe, companion);
            double milliseconds = TimeProvider.System.GetElapsedTime(closed).TotalMilliseconds;
            return gone
                ? pending with { Result = ProbeVerdict.Blocked, Detail = string.Create(CultureInfo.InvariantCulture, $"both processes were gone {milliseconds:F0} ms after the job handle was closed") }
                : pending with { Result = ProbeVerdict.Allowed, Detail = string.Create(CultureInfo.InvariantCulture, $"both processes were alive {milliseconds:F0} ms after the job handle was closed") };
        }
        finally
        {
            job.Dispose();
            if (!probe.HasExited)
            {
                probe.Kill(entireProcessTree: true);
            }

            if (companion is { HasExited: false })
            {
                companion.Kill();
            }

            companion?.Dispose();
        }
    }

    private static async Task<bool> GoneWithinLimitAsync(Process probe, Process companion)
    {
        using var limit = new CancellationTokenSource(SurvivalLimitMs);
        try
        {
            await probe.WaitForExitAsync(limit.Token);
            await companion.WaitForExitAsync(limit.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static Process Start(string planFile, string output) =>
        Process.Start(new ProcessStartInfo(ProbeToolchain.ProbePath, ["run", "--tier", "none", "--plan", planFile, "--out", output])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        })!;

    private static async Task<(string Plan, string Output)> WritePlanAsync(ProbePlan plan, string scratch, string name, CancellationToken cancellationToken)
    {
        string planFile = Path.Combine(scratch, $"control-{name}.json");
        await File.WriteAllTextAsync(planFile, JsonSerializer.Serialize(plan, ProbeJsonContext.Default.ProbePlan), cancellationToken);
        return (planFile, Path.Combine(scratch, $"control-{name}.jsonl"));
    }

    private static async Task<IReadOnlyList<ProbeResult>> ReadAsync(string output, CancellationToken cancellationToken) =>
        [.. (await File.ReadAllLinesAsync(output, cancellationToken))
            .Where(static line => line.Length > 0)
            .Select(static line => JsonSerializer.Deserialize(line, ProbeJsonContext.Default.ProbeResult)!)];
}
