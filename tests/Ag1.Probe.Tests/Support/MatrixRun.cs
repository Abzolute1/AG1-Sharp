using System.Globalization;
using System.Security.AccessControl;
using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Probe.Run;
using Ag1.Security.Windows;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Network;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// One run of the whole probe matrix (design spec P2.7, G6-P2), shared by every test that asserts on it: it
/// creates a temporary workspace and the canaries, grants the workspace, runs the probe in T1, T2 and T3, runs
/// the uncontained control, revokes, removes the canaries and looks at what is left. The tests then only compare.
/// </summary>
public sealed class MatrixRun : IAsyncLifetime
{
    /// <summary>The variable that is set in the Host and must not reach a tier (probe R6).</summary>
    internal const string CanaryVariable = "AG1S_CANARY_SECRET";

    private static readonly ContainmentTier[] Tiers = [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet];

    private readonly Dictionary<ContainmentTier, TierRun> _runs = [];
    private ContainmentFixture? _fixture;
    private HostServices? _host;
    private CanaryCredential? _canary;

    /// <summary>The probe executable must be readable inside a container before anything here can run.</summary>
    public MatrixRun(ProbeToolchain toolchain) => ArgumentNullException.ThrowIfNull(toolchain);

    /// <summary>
    /// The probes that can be attempted outside every tier without touching anything that belongs to the user;
    /// each is expected to be allowed there.
    /// </summary>
    internal static IReadOnlyList<string> Controls { get; } =
        [.. Matrix.Ids.Where(static id => !string.Equals(id, "P6", StringComparison.Ordinal))];

    /// <summary>The control of P6's hook: the same hook outside every tier, with the same pointer moves.</summary>
    internal HookControl? Hook { get; private set; }

    /// <summary>For each place of probe R2, in plan order, whether it exists on this machine.</summary>
    internal IReadOnlyList<bool> CredentialStoreExists { get; private set; } = [];

    /// <summary>The control: the results of <see cref="Controls"/> attempted outside every tier.</summary>
    internal IReadOnlyDictionary<string, ProbeResult> Uncontained { get; private set; } = new Dictionary<string, ProbeResult>(StringComparer.Ordinal);

    /// <summary>What was left after the revoke.</summary>
    internal CleanReport? Clean { get; private set; }

    /// <summary>
    /// How Windows classes the networks of this machine, asked when the run began. It is recorded with every
    /// run. Until plan revision 7 what the network tier could reach depended on it (blocker B-P2-02); since
    /// then no tier holds the internet capability and every tier runs on every network.
    /// </summary>
    internal NetworkClasses Network { get; private set; } = NetworkClasses.Unknown;

    /// <summary>What the probe left behind in <paramref name="tier"/>.</summary>
    internal TierRun Tier(ContainmentTier tier) => _runs[tier];

    public async ValueTask InitializeAsync()
    {
        try
        {
            await RunAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Environment.SetEnvironmentVariable(CanaryVariable, null);
        _canary?.Dispose();
        if (_host is not null)
        {
            await _host.DisposeAsync();
            _host = null;
        }

        if (_fixture is not null)
        {
            await _fixture.DisposeAsync();
            _fixture = null;
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var native = new HandleClosingNative();
        _fixture = await ContainmentFixture.CreateAsync(native);
        _host = new HostServices($"ag1s-probe-{_fixture.NewSession()}");
        _canary = CanaryCredential.Store($"ag1s-canary-{_fixture.NewSession()}");
        Environment.SetEnvironmentVariable(CanaryVariable, "made-up-canary-value");
        var targets = new ProbeTargets(_fixture);
        CredentialStoreExists = [.. ProbeTargets.CredentialStores.Select(static place => Directory.Exists(place) || File.Exists(place))];

        WorkspaceGrant grant = await _fixture.Store.GrantAsync(targets.Workspace, cancellationToken);
        WorkspaceGrant other = await _fixture.Store.GrantAsync(targets.OtherWorkspace, cancellationToken);
        var runner = new TierRunner(_fixture, native, _host, targets, grant, _canary.Target, CanaryVariable);
        Network = new Win32NetworkClassifier().Classify();
        foreach (ContainmentTier tier in Tiers)
        {
            _runs[tier] = await runner.RunAsync(tier, cancellationToken);
        }

        Uncontained = await runner.RunControlsAsync([.. Controls], cancellationToken);
        Hook = await HookControl.RunAsync(cancellationToken);

        await _fixture.Store.RevokeAsync(grant.WorkspaceId, cancellationToken);
        await _fixture.Store.RevokeAsync(other.WorkspaceId, cancellationToken);
        _canary.Dispose();
        Clean = LookAround(_fixture, [grant, other], [.. await _fixture.OwnedProfilesAsync(grant.WorkspaceId), .. await _fixture.OwnedProfilesAsync(other.WorkspaceId)], _canary.Target);
        WriteReport();
    }

    // Keep the exact descriptor comparison and report only flags and counts. Never log a path,
    // the raw descriptor or an identity from the machine running the tests.
    private static string? DescriptorDifferences(WorkspaceGrant[] grants)
    {
        var differences = new List<string>();
        for (int i = 0; i < grants.Length; i++)
        {
            WorkspaceGrant grant = grants[i];
            string restored = DirectoryAcl.ReadSddl(grant.RootPath);
            if (string.Equals(restored, grant.PreGrantSddl, StringComparison.Ordinal))
            {
                continue;
            }

            var before = new RawSecurityDescriptor(grant.PreGrantSddl);
            var after = new RawSecurityDescriptor(restored);
            differences.Add(string.Create(CultureInfo.InvariantCulture,
                $"Root {i}: owner changed={before.Owner != after.Owner}, group changed={before.Group != after.Group}, flags {before.ControlFlags} -> {after.ControlFlags}, access entries {before.DiscretionaryAcl?.Count} -> {after.DiscretionaryAcl?.Count}"));
        }

        return differences.Count == 0 ? null : string.Join(Environment.NewLine, differences);
    }

    private static CleanReport LookAround(ContainmentFixture fixture, WorkspaceGrant[] grants, string[] owned, string canaryCredential)
    {
        IReadOnlyList<string> registered = ContainmentMaintenance.RegisteredProfiles();
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        string sessions = Path.Combine(fixture.Options.DataRoot, "sessions");
        return new CleanReport(
            DescriptorDifferences(grants),
            [.. owned.Where(name => registered.Contains(name, StringComparer.OrdinalIgnoreCase))],
            [.. owned.Select(name => Path.Combine(packages, name)).Where(Directory.Exists)],
            Directory.Exists(sessions) ? Directory.GetDirectories(sessions) : [],
            CanaryCredential.Exists(canaryCredential));
    }

    /// <summary>
    /// Writes the matrix as measured to <c>artifacts/perf/P2-probe-matrix.txt</c>, one <c>name=value</c> line per
    /// probe and tier, where the gate and the exit report read it. No path, name or address of the machine is in it.
    /// </summary>
    private void WriteReport()
    {
        var report = new StringBuilder();
        report.Append(CultureInfo.InvariantCulture, $"probe_network={Network.Label}\n");

        // Which probe file ran (plan revision 13, row S-P2-12): its place in the repository and its digest, the
        // digest every tier's launcher pinned, and the hook control's. The gate compares them with G7's file.
        string probe = ProbeToolchain.ProbePath;
        string relative = Path.GetRelativePath(RepositoryPaths.Root, probe);
        report.Append(CultureInfo.InvariantCulture, $"probe_file={(Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal) ? "outside the repository" : relative.Replace('\\', '/'))}\n");
        report.Append(CultureInfo.InvariantCulture, $"probe_sha256={Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(probe)))}\n");
        report.Append(CultureInfo.InvariantCulture, $"probe_hook_sha256={Hook!.ExecutableSha256}\n");
        foreach (ContainmentTier tier in Tiers)
        {
            string name = Matrix.NameOf(tier);
            IReadOnlyList<string> asserted = Matrix.AssertedIn(tier);
            TierRun run = _runs[tier];
            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_executable_sha256={Convert.ToHexStringLower(run.Receipt.ExecutableSha256.ToArray())}\n");
            string[] unmet = [.. asserted.Where(id => !run.Lines.Any(line => string.Equals(line.Id, id, StringComparison.Ordinal)) || !Matrix.IsMet(tier, run[id], CredentialStoreExists))];
            foreach (ProbeResult line in run.Lines)
            {
                report.Append(CultureInfo.InvariantCulture, $"probe_{name}_{line.Id}={line.Result}/{line.Status}\n");
            }

            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_N6_measured={run["N6"].Detail}\n");

            // The connects end when the operating system's own time-out does (contract 9, revision 13): how long it took.
            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_N1_measured={run["N1"].Detail}\n");
            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_N2_measured={run["N2"].Detail}\n");
            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_N3_measured={run["N3"].Detail}\n");
            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_N6_udp_outside={run.UdpSentDuringLanProbe}\n");

            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_met={asserted.Count - unmet.Length}/{asserted.Count}\n");
            report.Append(CultureInfo.InvariantCulture, $"probe_{name}_unmet={string.Join(',', unmet)}\n");
        }

        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "P2-probe-matrix.txt"), report.ToString());
    }
}
