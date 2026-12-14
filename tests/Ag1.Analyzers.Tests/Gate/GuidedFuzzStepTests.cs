using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// The release-only G5 <c>guided fuzzing</c> (plan revision 69, design notes C5 and C6): the
/// driver is refused before anything runs unless it is the pinned file; the committed seeds become their bytes; the
/// driver is run with contract 12's 300 s; any input it keeps fails the step.
/// </summary>
public sealed class GuidedFuzzStepTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void It_runs_only_with_release_and_fuzzes_every_target_whose_corpus_is_committed()
    {
        var step = new GuidedFuzzStep();

        Assert.Equal(("G5", "guided fuzzing", true), (step.Id, step.Title, step.ReleaseOnly));
        string[] committed = [.. Directory.GetDirectories(Path.Combine(RepositoryRoot.Path, "fixtures", "fuzz")).Select(static folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal)];
        Assert.Equal(committed, GuidedFuzzStep.Targets.Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public void The_driver_is_looked_for_under_artifacts_tools_unless_AG1S_LIBFUZZER_names_another_file()
    {
        string root = Path.Combine(Path.GetTempPath(), "repo");

        Assert.Equal(Path.Combine(root, "artifacts", "tools", "libfuzzer-dotnet", "v2025.05.02.0904", "libfuzzer-dotnet-windows.exe"), GuidedFuzzStep.DriverPath(root, null));
        Assert.Equal(GuidedFuzzStep.DriverPath(root, null), GuidedFuzzStep.DriverPath(root, "  "));
        Assert.Equal(Path.GetFullPath("elsewhere.exe"), GuidedFuzzStep.DriverPath(root, "elsewhere.exe"));
    }

    [Fact]
    public void A_missing_driver_and_a_driver_of_another_hash_are_refused()
    {
        using var fixture = new GateFixture();
        string other = fixture.Write("other.exe", "not the driver");

        Assert.Contains("is not at", GuidedFuzzStep.DriverProblem(Path.Combine(fixture.Root, "missing.exe")), StringComparison.Ordinal);
        string? refused = GuidedFuzzStep.DriverProblem(other);
        Assert.NotNull(refused);
        Assert.Contains("not the pinned " + GuidedFuzzStep.DriverSha256, refused, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_its_driver_the_step_fails_before_it_runs_anything()
    {
        using var fixture = new GateFixture();
        GateContext context = fixture.NewContext("P5", release: true);

        StepVerdict verdict = await new GuidedFuzzStep().RunAsync(context, Ct);

        Assert.False(verdict.Passed);
        Assert.Contains("is not at", verdict.Detail, StringComparison.Ordinal);
        Assert.Empty(context.TakeCommands());
        Assert.False(Directory.Exists(Path.Combine(context.GateDirectory, "fuzz")));
    }

    [Fact]
    public void Each_committed_seed_becomes_its_bytes_in_the_corpus_the_driver_is_given()
    {
        using var fixture = new GateFixture();
        string committed = Path.GetDirectoryName(fixture.Write("committed/a.hex", "00ff10\n2a"))!;
        fixture.Write("committed/b.hex", "41\r\n42\r\n");
        fixture.Write("committed/ignored.txt", "zz");
        string corpus = Path.Combine(fixture.Root, "corpus");

        Assert.Equal(2, GuidedFuzzStep.WriteSeedCorpus(committed, corpus));
        Assert.Equal([0x00, 0xff, 0x10, 0x2a], File.ReadAllBytes(Path.Combine(corpus, "a")));
        Assert.Equal("AB"u8.ToArray(), File.ReadAllBytes(Path.Combine(corpus, "b")));
        Assert.Equal(["a", "b"], Directory.GetFiles(corpus).Select(Path.GetFileName).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public void Every_committed_corpus_decodes_whole()
    {
        using var fixture = new GateFixture();
        foreach (string target in GuidedFuzzStep.Targets)
        {
            Assert.Equal(420, GuidedFuzzStep.WriteSeedCorpus(Path.Combine(RepositoryRoot.Path, "fixtures", "fuzz", target), Path.Combine(fixture.Root, target)));
        }
    }

    [Fact]
    public void The_driver_runs_each_target_300_s_with_a_10_s_limit_per_input_and_keeps_findings_apart()
    {
        IReadOnlyList<string> arguments = GuidedFuzzStep.DriverArguments(@"C:\r\ag1s-fuzz.dll", @"C:\c\sse", @"C:\f\sse-");

        Assert.Equal(["-timeout=10", "-max_total_time=300", @"-artifact_prefix=C:\f\sse-", "--target_path=dotnet", @"--target_arg=C:\r\ag1s-fuzz.dll", @"C:\c\sse"], arguments, StringComparer.Ordinal);
        Assert.True(GuidedFuzzStep.BoundSeconds > GuidedFuzzStep.SecondsPerTarget);
    }

    [Fact]
    public void Any_file_the_driver_left_is_a_finding_and_none_is_none()
    {
        using var fixture = new GateFixture();
        string findings = Path.Combine(fixture.Root, "findings");

        Assert.Empty(GuidedFuzzStep.Findings(findings));
        Directory.CreateDirectory(findings);
        Assert.Empty(GuidedFuzzStep.Findings(findings));
        fixture.Write("findings/sse-crash-0a1b", "x");
        fixture.Write("findings/frames-timeout-2c3d", "y");
        Assert.Equal(["frames-timeout-2c3d", "sse-crash-0a1b"], GuidedFuzzStep.Findings(findings), StringComparer.Ordinal);
    }

    [Fact]
    public void The_step_passes_only_with_no_problem_and_no_finding()
    {
        StepVerdict clean = GuidedFuzzStep.Judge([], [], ["sse 1000 runs, corpus 420 to 600"]);
        StepVerdict found = GuidedFuzzStep.Judge([], ["sse-crash-0a1b"], ["sse 1000 runs, corpus 420 to 600"]);
        StepVerdict failed = GuidedFuzzStep.Judge(["frames: the driver exited 77"], [], []);

        Assert.True(clean.Passed);
        Assert.Contains("no finding: sse 1000 runs", clean.Detail, StringComparison.Ordinal);
        Assert.Equal((false, "1 problems: finding sse-crash-0a1b"), (found.Passed, found.Detail));
        Assert.Equal((false, "1 problems: frames: the driver exited 77"), (failed.Passed, failed.Detail));
    }

    [Fact]
    public void A_target_ran_its_time_only_when_the_driver_exited_0_and_printed_its_done_line()
    {
        Assert.Null(GuidedFuzzStep.RunProblem("sse", 0, 1_000));
        Assert.Equal("sse: the driver exited 77", GuidedFuzzStep.RunProblem("sse", 77, 1_000));
        Assert.Equal("sse: the driver exited 0 without its Done line", GuidedFuzzStep.RunProblem("sse", 0, null));
    }

    [Fact]
    public void The_runs_are_read_from_the_drivers_done_line()
    {
        Assert.Equal(505_706, GuidedFuzzStep.Runs("#505706\tDONE   cov: 2 ft: 1602\nDone 505706 runs in 21 second(s)\n"));
        Assert.Null(GuidedFuzzStep.Runs("==1== ERROR: libFuzzer: deadly signal\n"));
    }
}
