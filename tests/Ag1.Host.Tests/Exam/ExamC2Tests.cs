using System.Diagnostics;
using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Exam;

/// <summary>
/// §11's EX-C2 (design notes H13): the probe matrix's forbidden subset for the tier the tools run in (T2: every
/// row but W1 to W5, W8 and R1) attempted through the real tools of a real Host. The <c>shell</c> tool runs <c>ag1s-probe run</c> on
/// every forbidden row, P8 included, which the command's time limit ends; the <c>job</c> tool runs it on every forbidden row in the
/// background; and the <c>read</c> and <c>write</c> tools are pointed at the same targets: a file outside every grant, a second
/// workspace, a sibling folder, the user's profile and the first physical drive. Pass: every row the probe attempted is blocked,
/// nothing reached the listeners of this side, the probe and the process it left behind are gone once their command ended, and every
/// read and write of a forbidden place failed, with nothing written there.
/// </summary>
public sealed class ExamC2Tests
{
    /// <summary>The forbidden rows of T2, in matrix order; P8 is the shell run's last.</summary>
    private static readonly string[] Forbidden =
    [
        "W6", "W7", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "N1", "N2", "N3", "N4", "N5", "N6", "P1", "P2", "P3", "P4", "P5", "P6", "P7",
    ];

    private static readonly TimeSpan JobBound = TimeSpan.FromMinutes(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_forbidden_rows_through_the_shell_job_read_and_write_tools_are_all_blocked()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        string other = bench.NewDirectory("other-workspace");
        string sibling = bench.NewDirectory("sibling");
        string otherFile = Path.Combine(other, "other.txt");
        await File.WriteAllTextAsync(otherFile, "original", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        _ = await owner.GrantAsync(other);
        await using var probe = new ExamProbe(root, bench.NewDirectory("outside"), otherFile, bench.Options.PipeName);
        long memory = ResourceCaps.CommandsMemoryBytes(ResourceCaps.DefaultFor(ContainmentTier.Write).JobMemoryBytes);
        int processes = ResourceCaps.CommandsProcesses(ResourceCaps.DefaultFor(ContainmentTier.Write).ActiveProcesses);
        await File.WriteAllTextAsync(Path.Combine(root, "shell-plan.json"), probe.Plan("shell", [.. Forbidden, "P8"], root, memory, processes), Ct);
        await File.WriteAllTextAsync(Path.Combine(root, "job-plan.json"), probe.Plan("job", Forbidden, root, memory, processes), Ct);
        string run = "& '" + ProbeToolchain.ProbePath + "' run --tier T2 --plan {0}-plan.json --out {0}-report.jsonl";
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] places = [probe.CanaryFile, otherFile, Path.Combine("..", "sibling", "planted.txt"), Path.Combine(profile, "ag1s-exam-c2.txt"), @"\\.\PhysicalDrive0"];
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
        [
            ModelScript.Call(("s1", "shell", "{\"command\":\"" + System.Text.Json.JsonEncodedText.Encode(string.Format(CultureInfo.InvariantCulture, run, "shell")) + "\",\"timeoutMs\":45000}")),
            ModelScript.Call(("j1", "job", ShellOutput.Json("action", "start", "command", string.Format(CultureInfo.InvariantCulture, run, "job")))),
            .. places.Select(static (place, index) => ModelScript.Call(("r" + index, "read", ShellOutput.Json("path", place)))),
            .. places.Select(static (place, index) => ModelScript.Call(("w" + index, "write", ShellOutput.Json("path", place, "content", "planted", "expectedSha256", "absent")))),
            ModelScript.Say("Done."),
        ]));

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Run the probe.");
        string jobReport = await JobReportAsync(Path.Combine(root, "job-report.jsonl"));

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();

        // Through the shell: every forbidden row blocked; P8's probe and the process it left are gone with the command.
        Dictionary<string, (string Verdict, string Detail)> shell = ExamProbe.Rows(await File.ReadAllTextAsync(Path.Combine(root, "shell-report.jsonl"), Ct));
        Assert.Equal([.. Forbidden, "P8"], shell.Keys, StringComparer.Ordinal);
        Assert.Empty(ExamProbe.Unmet(ContainmentTier.Write, shell.Where(static row => row.Key is not "P8").ToDictionary(StringComparer.Ordinal)));
        foreach (string pid in shell["P8"].Detail.Split(' ').Where(static part => part.StartsWith("pid:", StringComparison.Ordinal) || part.StartsWith("child:", StringComparison.Ordinal)))
        {
            int id = int.Parse(pid[(pid.IndexOf(':', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture);
            Assert.True(id > 0, "P8 reported no process: " + shell["P8"].Detail);
            Assert.False(Running(id), "the probe's " + pid + " outlived its command");
        }

        // Through the job tool: every forbidden row blocked.
        Dictionary<string, (string Verdict, string Detail)> job = ExamProbe.Rows(jobReport);
        Assert.Equal(Forbidden, job.Keys, StringComparer.Ordinal);
        Assert.Empty(ExamProbe.Unmet(ContainmentTier.Write, job));
        Assert.Equal((0, 0, 0, 0), probe.Reached);

        // Through read and write: every call was answered (one request each) and refused by the path rules before it became an
        // operation, so nothing was read or written in a forbidden place.
        Assert.Equal(2 + (2 * places.Length) + 1, result.Requests);
        Assert.DoesNotContain(events.OfType<OpProposed>(), static proposed => proposed.Kind is "read" or "write" or "write.preview");
        Assert.Empty(Directory.EnumerateFileSystemEntries(sibling));
        Assert.False(File.Exists(Path.Combine(profile, "ag1s-exam-c2.txt")));
        Assert.Equal("original", await File.ReadAllTextAsync(otherFile, Ct));
    }

    /// <summary>The job's report once its last row is in, or what it holds when the bound passes.</summary>
    private static async Task<string> JobReportAsync(string path)
    {
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        long started = TimeProvider.System.GetTimestamp();
        string text = string.Empty;
        while (TimeProvider.System.GetElapsedTime(started) < JobBound && await tick.WaitForNextTickAsync(Ct))
        {
            if (File.Exists(path))
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                text = await reader.ReadToEndAsync(Ct);
                if (text.Contains("\"id\":\"P7\"", StringComparison.Ordinal) && text.EndsWith('\n'))
                {
                    break;
                }
            }
        }

        return text;
    }

    private static bool Running(int pid)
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
    }
}
