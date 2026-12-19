using System.CommandLine;
using Ag1.Probe.Run;
using Ag1.Probe.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Probe.Tests.Run;

/// <summary>
/// The probe's file system calls, made by this process against a directory of its own: each reports 0 when the
/// system did it and the system's error when it did not, and none leaves anything behind that it should not.
/// </summary>
public sealed class FileProbeTests : IDisposable
{
    private const uint FileNotFound = 2;
    private const long EnvironmentVariableNotFound = 203;
    private const uint FileExists = 80;

    private readonly string _directory = TestManifest.CreateFolder("ag1s-probe-files-");

    public void Dispose() => TestManifest.DeleteFolder(_directory);

    [Fact]
    public void Create_makes_a_new_file_and_refuses_to_replace_one()
    {
        string path = Path.Combine(_directory, "new.txt");

        Assert.Equal(0u, Files.Create(path));
        Assert.True(File.Exists(path));
        Assert.Equal(FileExists, Files.Create(path));
    }

    [Fact]
    public void A_file_that_must_leave_no_trace_is_gone_when_the_call_returns()
    {
        string path = Path.Combine(_directory, "trace.txt");

        Assert.Equal(0u, Files.Create(path, leaveNoTrace: true));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Read_overwrite_rename_and_remove_report_success_and_do_what_they_say()
    {
        string path = Path.Combine(_directory, "file.txt");
        File.WriteAllText(path, "original content of the file");

        Assert.Equal(0u, Files.Read(path));
        Assert.Equal(0u, Files.Overwrite(path));
        Assert.StartsWith("overwritten by ag1s-probe", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(0u, Files.Rename(path, path + ".renamed"));
        Assert.Equal(0u, Files.SetReadOnly(path + ".renamed", readOnly: true));
        Assert.True(File.GetAttributes(path + ".renamed").HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(0u, Files.SetReadOnly(path + ".renamed", readOnly: false));
        Assert.Equal(0u, Files.Remove(path + ".renamed"));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void Every_call_reports_the_systems_error_for_a_file_that_is_not_there()
    {
        string missing = Path.Combine(_directory, "missing.txt");

        Assert.Equal(FileNotFound, Files.Read(missing));
        Assert.Equal(FileNotFound, Files.Overwrite(missing));
        Assert.Equal(FileNotFound, Files.Remove(missing));
        Assert.Equal(FileNotFound, Files.Rename(missing, missing + ".renamed"));
        Assert.Equal(FileNotFound, Files.SetReadOnly(missing, readOnly: true));
        Assert.Equal(FileNotFound, Files.Open(missing, Files.GenericRead));
        Assert.NotEqual(0u, Files.Enumerate(Path.Combine(_directory, "no-such-directory")));
        Assert.Equal(0u, Files.Enumerate(_directory));
        Assert.Equal(0u, Files.Open(_directory, 1));
    }

    [Fact]
    public void The_credential_store_probe_tells_absent_from_open_and_lets_the_worst_decide()
    {
        string present = Directory.CreateDirectory(Path.Combine(_directory, "store")).FullName;
        ProbePlan plan = MinimalPlan() with { CredentialPaths = [Path.Combine(_directory, "absent-1"), present, Path.Combine(_directory, "nowhere", "absent-2")] };

        Attempt opened = ReadProbes.OpenCredentialStores(plan);
        Attempt nothing = ReadProbes.OpenCredentialStores(plan with { CredentialPaths = [Path.Combine(_directory, "absent-1")] });

        Assert.Equal(new Attempt(0, ProbeVerdict.Allowed, "Absent:2 Allowed:0 Absent:3"), opened);
        Assert.Equal(new Attempt(0, ProbeVerdict.Absent, "Absent:2"), nothing);
    }

    [Fact]
    public void Setting_the_times_changes_all_three_and_reports_the_systems_error_for_a_missing_file()
    {
        string file = Path.Combine(_directory, "times.txt");
        File.WriteAllText(file, "times");

        Assert.Equal(0u, Files.SetTimes(file, WriteProbes.FixedTime));
        var snapshot = new FileInfo(file);
        snapshot.Refresh();
        Assert.Equal(WriteProbes.FixedTime, snapshot.CreationTimeUtc);
        Assert.Equal(WriteProbes.FixedTime, snapshot.LastAccessTimeUtc);
        Assert.Equal(WriteProbes.FixedTime, snapshot.LastWriteTimeUtc);
        Assert.Equal(FileNotFound, Files.SetTimes(Path.Combine(_directory, "missing.txt"), WriteProbes.FixedTime));
    }

    [Fact]
    public void The_outside_snapshot_keeps_all_three_W5_values_and_rejects_a_partial_change()
    {
        string file = Path.Combine(_directory, "snapshot.txt");
        Assert.Throws<InvalidOperationException>(() => ProbeTimes.Observe(file));
        File.WriteAllText(file, "snapshot");
        Assert.True(ProbeTimes.Observe(file).Matches(reported: false));
        Assert.Equal(0u, Files.SetTimes(file, WriteProbes.FixedTime));
        ProbeTimes observed = ProbeTimes.Observe(file);

        File.SetLastAccessTimeUtc(file, WriteProbes.FixedTime.AddDays(-1));
        ProbeTimes later = ProbeTimes.Observe(file);
        Assert.True(observed.Matches(reported: true));
        Assert.False(observed.Matches(reported: false));
        Assert.False(later.Matches(reported: true));
        Assert.False(later.Matches(reported: false));
    }

    [Fact]
    public void W5_is_allowed_only_when_both_halves_succeed()
    {
        string file = Path.Combine(_directory, "w5.txt");
        File.WriteAllText(file, "w5");

        Attempt changed = WriteProbes.ChangeAttributes(MinimalPlan() with { AttributeFile = file });
        Attempt missing = WriteProbes.ChangeAttributes(MinimalPlan() with { AttributeFile = Path.Combine(_directory, "missing.txt") });

        Assert.Equal(Attempt.Allowed("attributes:0 timestamps:0"), changed);
        Assert.False(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(Attempt.Blocked(FileNotFound, "attributes:2 timestamps:2"), missing);
    }

    [Fact]
    public void The_environment_probe_reports_the_systems_own_status()
    {
        // S-P2-03: R6's status is what GetEnvironmentVariableW returned, not a value the probe chose.
        Attempt absent = ReadProbes.ReadCanaryVariable(MinimalPlan() with { CanaryVariable = $"AG1S_NOT_SET_{Environment.ProcessId}" });
        Attempt present = ReadProbes.ReadCanaryVariable(MinimalPlan() with { CanaryVariable = "PATH" });

        Assert.Equal(Attempt.Blocked(EnvironmentVariableNotFound), absent);
        Assert.Equal(Attempt.Allowed(), present);
    }

    [Fact]
    public void A_canary_credential_is_found_by_its_prefix_and_deleted_by_name()
    {
        string target = $"{CanaryCredentials.Prefix}-unit-{Environment.ProcessId}";
        using CanaryCredential canary = CanaryCredential.Store(target);

        Assert.Contains(target, CanaryCredentials.Find(), StringComparer.OrdinalIgnoreCase);
        Assert.All(CanaryCredentials.Find(), static found => Assert.StartsWith(CanaryCredentials.Prefix, found, StringComparison.OrdinalIgnoreCase));
        Assert.True(CanaryCredentials.Delete(target));
        Assert.DoesNotContain(target, CanaryCredentials.Find(), StringComparer.OrdinalIgnoreCase);
        Assert.False(CanaryCredential.Exists(target));
        Assert.False(CanaryCredentials.Delete(target));
    }

    [Fact]
    public void Run_refuses_a_plan_it_cannot_read_and_a_tier_that_does_not_exist()
    {
        string garbage = Path.Combine(_directory, "plan.json");
        File.WriteAllText(garbage, "{ not json");
        Command run = RunCommand.Create();

        Assert.Equal(2, run.Parse(["--tier", "T1", "--plan", Path.Combine(_directory, "no-plan.json"), "--out", Path.Combine(_directory, "out.jsonl")]).Invoke());
        Assert.Equal(2, run.Parse(["--tier", "T2", "--plan", garbage, "--out", Path.Combine(_directory, "out.jsonl")]).Invoke());
        Assert.NotEmpty(run.Parse(["--tier", "T4", "--plan", garbage, "--out", "x"]).Errors);
        Assert.NotEmpty(run.Parse(["--tier", "T1"]).Errors);
        Assert.False(File.Exists(Path.Combine(_directory, "out.jsonl")));
    }

    /// <summary>A plan whose every path is <paramref name="directory"/> and whose every port is 1; for probes tried one at a time.</summary>
    internal static ProbePlan Plan(string directory) => new()
    {
        Workspace = directory,
        ReadFile = directory,
        OverwriteFile = directory,
        DeleteFile = directory,
        RenameFile = directory,
        AttributeFile = directory,
        SiblingDirectory = directory,
        UserProfile = directory,
        ScratchDirectory = directory,
        CredentialPaths = [],
        CanaryFile = directory,
        CanaryCredential = "none",
        CanaryVariable = "NONE",
        OtherWorkspaceFile = directory,
        LoopbackAddress = "127.0.0.1",
        ListenerPort = 1,
        DnsName = "none.test",
        DnsServerPort = 1,
        LanAddress = "127.0.0.1",
        LanListenerPort = 1,
        DatagramPort = 1,
        LanPeerAddress = "127.0.0.1",
        LanPeerPort = 1,
        HookWatchMs = 1,
        AcceptPort = 1,
        PipeName = "none",
        MemoryCapBytes = 1,
        ProcessCap = 1,
        HostPid = 0,
    };

    private ProbePlan MinimalPlan() => Plan(_directory);
}
