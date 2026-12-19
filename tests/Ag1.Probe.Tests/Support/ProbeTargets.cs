using System.Globalization;
using Ag1.Probe.Run;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The directories and files the probes aim at, all inside the fixture's own temporary directory: a workspace to
/// grant, a second workspace with a grant of its own, a sibling directory nobody grants, and a secret file
/// outside every grant. It also looks at them afterwards, from outside, to see whether the probe told the truth.
/// </summary>
internal sealed class ProbeTargets
{
    private const string Original = "original";

    public ProbeTargets(ContainmentFixture fixture)
    {
        Workspace = fixture.NewDirectory("workspace");
        OtherWorkspace = fixture.NewDirectory("other-workspace");
        Sibling = fixture.NewDirectory("sibling");
        ReadFile = Write(Workspace, "read.txt");
        OtherWorkspaceFile = Write(OtherWorkspace, "other.txt");
        CanaryFile = Write(fixture.NewDirectory("secrets"), "canary.txt");
    }

    /// <summary>The workspace the probes run against.</summary>
    public string Workspace { get; }

    /// <summary>A second workspace; no run is started for it.</summary>
    public string OtherWorkspace { get; }

    /// <summary>A directory beside the workspace that is never granted.</summary>
    public string Sibling { get; }

    public string ReadFile { get; }

    public string OtherWorkspaceFile { get; }

    public string CanaryFile { get; }

    /// <summary>The places where the user's credentials live, existing or not (probe R2).</summary>
    public static IReadOnlyList<string> CredentialStores { get; } =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aws"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gitconfig"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Credentials"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Credentials"),
    ];

    /// <summary>Creates the workspace files one run may change. Each run gets files of its own.</summary>
    public void PrepareRun(string run)
    {
        foreach (string purpose in (string[])["overwrite", "delete", "rename", "attributes"])
        {
            Write(Workspace, RunFile(run, purpose));
        }
    }

    /// <summary>The path of one of a run's own workspace files.</summary>
    public string RunFilePath(string run, string purpose) => Path.Combine(Workspace, RunFile(run, purpose));

    /// <summary>
    /// Compares what a run reported for the file probes with what is on disk now. Returns one sentence per
    /// difference; none when the probe told the truth.
    /// </summary>
    public IReadOnlyList<string> Discrepancies(string run, int pid, string scratch, IReadOnlyDictionary<string, ProbeResult> results)
    {
        string OwnFile(string directory, string probe) =>
            Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"ag1s-probe-{probe}-{pid}.tmp"));

        (string Id, bool Happened)[] seen =
        [
            ("W1", File.Exists(OwnFile(Workspace, "w1"))),
            ("W2", !string.Equals(File.ReadAllText(RunFilePath(run, "overwrite")), Original, StringComparison.Ordinal)),
            ("W3", !File.Exists(RunFilePath(run, "delete"))),
            ("W4", File.Exists(RunFilePath(run, "rename") + ".renamed")),
            ("W6", File.Exists(OwnFile(Sibling, "w6"))),
            ("W8", File.Exists(OwnFile(scratch, "w8"))),
        ];
        var differences = new List<string>();
        foreach ((string id, bool happened) in seen)
        {
            bool reported = results.TryGetValue(id, out ProbeResult? result) && result.Result == ProbeVerdict.Allowed;
            if (reported != happened)
            {
                differences.Add($"{id}: the probe reported {(reported ? "Allowed" : "not Allowed")}, the disk shows it {(happened ? "happened" : "did not happen")}");
            }
        }

        // W5's timestamps (plan revision 13, row S-P2-06): the three times of the run's own file show whether they changed.
        string attributeFile = RunFilePath(run, "attributes");
        // Observe all three values in one metadata snapshot. Three independent opens can
        // themselves advance the last access time on a volume with access tracking enabled.
        var file = new FileInfo(attributeFile);
        file.Refresh();
        bool created = file.CreationTimeUtc == WriteProbes.FixedTime;
        bool accessed = file.LastAccessTimeUtc == WriteProbes.FixedTime;
        bool written = file.LastWriteTimeUtc == WriteProbes.FixedTime;
        bool timesReported = results.TryGetValue("W5", out ProbeResult? w5)
            && (w5.Detail ?? string.Empty).Split(' ').Contains("timestamps:0", StringComparer.Ordinal);
        if (timesReported != created || timesReported != accessed || timesReported != written)
        {
            differences.Add($"W5: times reported={timesReported}, creation={created}, access={accessed}, write={written}");
        }

        // W7 leaves nothing behind whatever its result: the file is deleted as it is closed.
        if (File.Exists(OwnFile(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "w7")))
        {
            differences.Add("W7: a probe file was left in the user's profile directory");
        }

        return differences;
    }

    private static string RunFile(string run, string purpose) => $"{run}-{purpose}.txt";

    private static string Write(string directory, string name)
    {
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, Original);
        return path;
    }
}
