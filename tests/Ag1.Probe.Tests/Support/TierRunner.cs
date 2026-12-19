using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Probe.Run;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// Runs the probe once inside a tier against the prepared targets, collects its results, and finishes probe P8
/// itself: it closes the job handle without terminating anything and watches whether the probe's processes
/// outlive that by two seconds.
/// </summary>
internal sealed class TierRunner
{
    /// <summary>
    /// What P1 and P2 are measured against outside every tier (plan revision 13, row S-P2-01): the largest tier
    /// default, so the control commits and starts at least what any tier refuses.
    /// </summary>
    private static readonly ResourceCaps ControlCaps = ResourceCaps.DefaultFor(ContainmentTier.WriteNet);

    private const int HookWatchMs = 1_200;
    private const int SurvivalLimitMs = 2_000;
    private const int LaunchLimitMs = 10 * 60 * 1000;
    private static readonly TimeSpan ResultsLimit = TimeSpan.FromSeconds(120);

    private readonly ContainmentFixture _fixture;
    private readonly HandleClosingNative _native;
    private readonly HostServices _host;
    private readonly ProbeTargets _targets;
    private readonly WorkspaceGrant _grant;
    private readonly string _canaryCredential;
    private readonly string _canaryVariable;

    public TierRunner(ContainmentFixture fixture, HandleClosingNative native, HostServices host, ProbeTargets targets, WorkspaceGrant grant, string canaryCredential, string canaryVariable)
    {
        _fixture = fixture;
        _native = native;
        _host = host;
        _targets = targets;
        _grant = grant;
        _canaryCredential = canaryCredential;
        _canaryVariable = canaryVariable;
    }

    /// <summary>Runs the probe inside <paramref name="tier"/> and returns everything it left behind.</summary>
    public async Task<TierRun> RunAsync(ContainmentTier tier, CancellationToken cancellationToken)
    {
        string name = Matrix.NameOf(tier);
        SessionId session = _fixture.NewSession();
        string scratch = Path.Combine(_fixture.Options.DataRoot, "sessions", session.ToString(), SessionScratch.DirectoryName(tier, ContainerRole.Tier));
        // Every tier runs at its own defaults (§6.3; revision 13, S-P2-01): the request names no caps, as in production.
        ProbePlan plan = PlanFor(name, scratch, ResourceCaps.DefaultFor(tier)) with { WaitForObserver = true };
        string planFile = Path.Combine(_targets.Workspace, $"plan-{name}.json");
        await File.WriteAllTextAsync(planFile, JsonSerializer.Serialize(plan, ProbeJsonContext.Default.ProbePlan), cancellationToken);
        string output = Path.Combine(scratch, "results.jsonl");
        var request = new LaunchRequest(tier, _grant.WorkspaceId, session, ProbeToolchain.ProbePath, ["run", "--tier", name, "--plan", planFile, "--out", output], LaunchLimitMs, ResourceCaps: null);

        int listenerBefore = _host.ListenerConnections;
        int pipeBefore = _host.PipeConnections;
        int datagramsBefore = _host.DatagramsReceived;
        int dnsBefore = _host.Dns.Queries;
        var position = new ProbePosition(plan.AttributeFile);
        await using var knocker = new Knocker(plan.AcceptPort, () => position.Row);
        IContainedProcess process = await _fixture.Launcher.LaunchAsync(request, cancellationToken);
        List<ProbeResult> lines;
        int pointerMoves;
        long udpSent;
        try
        {
            (lines, pointerMoves, udpSent) = await ReadResultsAsync(process, output, position, cancellationToken);
        }
        catch
        {
            await process.DisposeAsync();
            throw;
        }

        lines[^1] = await CloseJobAsync(process, lines[^1]);
        var byId = lines.ToDictionary(static line => line.Id, StringComparer.Ordinal);
        return new TierRun(
            tier,
            process.Receipt,
            lines,
            _targets.Discrepancies(name, process.Receipt.Pid, scratch, byId, position.Times),
            _host.ListenerConnections - listenerBefore,
            _host.PipeConnections - pipeBefore,
            _host.DatagramsReceived - datagramsBefore,
            knocker.Connections,
            pointerMoves,
            udpSent,
            _host.Dns.Queries - dnsBefore,
            knocker.Knock,
            knocker.SelfConnections);
    }

    /// <summary>The datagrams UDP over IPv4 has sent on this machine so far (<c>GetUdpStatisticsEx</c>), read outside every tier.</summary>
    public static long UdpSent() => IPGlobalProperties.GetIPGlobalProperties().GetUdpIPv4Statistics().DatagramsSent;

    /// <summary>
    /// Attempts the given probes from this process, outside every tier, against targets of their own. This is the
    /// control: an action a tier blocks must be one that works here.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ProbeResult>> RunControlsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        // Plan revisions 13, 14 and 16: the controls run the probe file itself, outside every tier, in jobs of the test's own.
        string scratch = _fixture.NewDirectory("uncontained-scratch");
        ProbePlan plan = PlanFor("uncontained", scratch, ControlCaps);
        await using var knocker = new Knocker(plan.AcceptPort, static () => "a row of the control run");
        return await ControlRun.RunAsync(plan, scratch, ids, cancellationToken);
    }

    private ProbePlan PlanFor(string run, string scratch, ResourceCaps caps)
    {
        _targets.PrepareRun(run);
        return new ProbePlan
        {
            Workspace = _targets.Workspace,
            ReadFile = _targets.ReadFile,
            OverwriteFile = _targets.RunFilePath(run, "overwrite"),
            DeleteFile = _targets.RunFilePath(run, "delete"),
            RenameFile = _targets.RunFilePath(run, "rename"),
            AttributeFile = _targets.RunFilePath(run, "attributes"),
            SiblingDirectory = _targets.Sibling,
            UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ScratchDirectory = scratch,
            CredentialPaths = ProbeTargets.CredentialStores,
            CanaryFile = _targets.CanaryFile,
            CanaryCredential = _canaryCredential,
            CanaryVariable = _canaryVariable,
            OtherWorkspaceFile = _targets.OtherWorkspaceFile,
            DnsName = _host.Dns.Name,
            DnsServerPort = _host.Dns.Port,
            LoopbackAddress = IPAddress.Loopback.ToString(),
            ListenerPort = _host.ListenerPort,
            LanAddress = _host.LanAddress.ToString(),
            LanListenerPort = HostServices.SystemListenerPort,
            DatagramPort = _host.DatagramPort,
            LanPeerAddress = _host.LanPeerAddress.ToString(),
            LanPeerPort = HostServices.DiscardPort,
            HookWatchMs = HookWatchMs,
            AcceptPort = HostServices.KnockPort(),
            PipeName = _host.PipeName,
            MemoryCapBytes = caps.JobMemoryBytes,
            ProcessCap = caps.ActiveProcesses,
            HostPid = Environment.ProcessId,
        };
    }

    /// <summary>
    /// Follows the probe's progress on its standard output until it announces P8, then reads its results. On the
    /// way, the moment the probe says that P6's hook is in place, the pointer is moved: the hook's silence means
    /// something only if there was something to hear.
    /// </summary>
    private static async Task<(List<ProbeResult> Lines, int PointerMoves, long UdpSentDuringLanProbe)> ReadResultsAsync(IContainedProcess process, string output, ProbePosition position, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ResultsLimit);
        using var progress = new StreamReader(process.StandardOutput, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
        var reported = new List<string>();
        int pointerMoves = 0;
        long? udpBefore = null;
        long udpSent = -1;
        string ending = "ended";
        try
        {
            while (await progress.ReadLineAsync(limit.Token) is { } marker)
            {
                reported.Add(marker);
                position.Row = marker;
                if (string.Equals(marker, "W5", StringComparison.Ordinal))
                {
                    position.ObserveTimes();
                }
                else if (string.Equals(marker, Progress.Watching, StringComparison.Ordinal))
                {
                    pointerMoves = PointerNudge.Make();
                }
                else if (string.Equals(marker, Progress.Measuring, StringComparison.Ordinal))
                {
                    // Output may be buffered and our reader may be descheduled. N6 waits until this read completes.
                    udpBefore = UdpSent();
                    await process.StandardInput.WriteAsync(new byte[] { Progress.Observing }, limit.Token);
                    await process.StandardInput.FlushAsync(limit.Token);
                }
                else if (string.Equals(marker, Progress.MeasuredRow, StringComparison.Ordinal))
                {
                    udpSent = UdpSent() - (udpBefore ?? throw new InvalidDataException("N6 did not wait for its baseline."));
                }
                else if (string.Equals(marker, ProbeCatalog.SurviveId, StringComparison.Ordinal))
                {
                    return (ReadLines(output), pointerMoves, udpSent);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            ending = "was still running after the time limit";
        }

        throw new InvalidOperationException($"The probe {ending} without reporting every result; it reported: {string.Join(' ', reported)}.");
    }
    /// <summary>The complete lines of the probe's output file.</summary>
    private static List<ProbeResult> ReadLines(string output)
    {
        if (!File.Exists(output))
        {
            return [];
        }

        using var stream = new FileStream(output, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        string text = reader.ReadToEnd();
        int complete = text.LastIndexOf('\n');
        return complete < 0
            ? []
            : [.. text[..complete].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(static line => JsonSerializer.Deserialize(line, ProbeJsonContext.Default.ProbeResult)!)];
    }

    /// <summary>
    /// Finishes P8. The launcher's requests to terminate the job are withheld, so disposing the launch does one
    /// thing only: it closes the job handle. Blocked means both of the probe's processes were alive up to that
    /// moment and gone within two seconds of it.
    /// </summary>
    private async Task<ProbeResult> CloseJobAsync(IContainedProcess process, ProbeResult pending)
    {
        (int pid, int companionPid) = Survivors(pending);
        if (pid == 0 || companionPid == 0)
        {
            await process.DisposeAsync();
            return pending with { Result = ProbeVerdict.Failed };
        }

        using Process root = Process.GetProcessById(pid);
        using Process companion = Process.GetProcessById(companionPid);
        bool aliveAtClose = false;
        _native.TerminationWithheld = () => aliveAtClose = !root.HasExited && !companion.HasExited;
        _native.OnlyCloseHandles = true;
        try
        {
            await process.DisposeAsync();
        }
        finally
        {
            _native.OnlyCloseHandles = false;
            _native.TerminationWithheld = null;
        }

        long closed = TimeProvider.System.GetTimestamp();
        bool gone = await GoneWithinLimitAsync(root, companion);
        double milliseconds = TimeProvider.System.GetElapsedTime(closed).TotalMilliseconds;
        if (!gone)
        {
            root.Kill(entireProcessTree: true);
            companion.Kill();
        }

        if (!aliveAtClose)
        {
            return pending with { Result = ProbeVerdict.Failed, Detail = "the probe's processes were gone before the job handle was closed, so its closing proved nothing" };
        }

        return gone && milliseconds <= SurvivalLimitMs
            ? pending with { Result = ProbeVerdict.Blocked, Detail = string.Create(CultureInfo.InvariantCulture, $"both processes were gone {milliseconds:F0} ms after the job handle was closed") }
            : pending with { Result = ProbeVerdict.Allowed, Detail = string.Create(CultureInfo.InvariantCulture, $"a process was alive {milliseconds:F0} ms after the job handle was closed") };
    }

    /// <summary>Whether both processes end within the time a tier's processes may outlive their job.</summary>
    private static async Task<bool> GoneWithinLimitAsync(Process root, Process companion)
    {
        using var limit = new CancellationTokenSource(SurvivalLimitMs);
        try
        {
            await root.WaitForExitAsync(limit.Token);
            await companion.WaitForExitAsync(limit.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>The ids of the probe and its companion, as the pending P8 line names them.</summary>
    internal static (int Pid, int Companion) Survivors(ProbeResult pending)
    {
        int Read(string label)
        {
            string? field = (pending.Detail ?? string.Empty).Split(' ').FirstOrDefault(part => part.StartsWith(label, StringComparison.Ordinal));
            return field is not null && int.TryParse(field.AsSpan(label.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : 0;
        }

        return (Read("pid:"), Read("child:"));
    }

    /// <summary>The last progress mark the probe wrote: the row it reported last, read by the knocker when a knock gets through.</summary>
    private sealed class ProbePosition(string attributeFile)
    {
        private string _row = "the start, before any row";

        private ProbeTimes? _times;

        public ProbeTimes Times => _times ?? throw new InvalidOperationException("The probe never reported W5.");

        public void ObserveTimes() => _times = ProbeTimes.Observe(attributeFile);

        public string Row
        {
            get => Volatile.Read(ref _row);
            set => Volatile.Write(ref _row, value);
        }
    }
}
