using System.Text.Json;
using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>The runner rules of design spec §9.0.</summary>
public sealed class GateRunnerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("P0")]
    [InlineData("P10")]
    [InlineData("P9")]
    [InlineData("p1")]
    [InlineData("")]
    [InlineData("P1 ")]
    public async Task An_unknown_phase_exits_2_and_runs_nothing(string phase)
    {
        using var fixture = new GateFixture();

        int exit = await fixture.NewRunner(PhaseRegistry.CreateDefault()).RunAsync(phase, release: false, Ct);

        Assert.Equal(2, exit);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "artifacts")));
        Assert.Contains("not registered", fixture.Log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_registered_phase_without_steps_exits_2_there_is_no_placeholder_pass()
    {
        using var fixture = new GateFixture();
        PhaseRegistry registry = new PhaseRegistry().Add("P1", static () => []);

        Assert.Equal(GateRunner.ExitUnknownPhase, await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct));
    }

    [Fact]
    public async Task A_failing_step_fails_the_gate_and_stops_it()
    {
        using var fixture = new GateFixture();
        FakeStep first = FakeStep.Passing("G0");
        FakeStep broken = FakeStep.Failing("G1");
        FakeStep never = FakeStep.Passing("G2");
        PhaseRegistry registry = new PhaseRegistry().Add("P1", () => [first, broken, never]);

        int exit = await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);

        Assert.Equal(1, exit);
        Assert.True(first.Ran);
        Assert.True(broken.Ran);
        Assert.False(never.Ran);
        using JsonDocument report = ReadReport(fixture);
        Assert.False(report.RootElement.GetProperty("passed").GetBoolean());
        Assert.Equal(2, report.RootElement.GetProperty("steps").GetArrayLength());
        Assert.Contains("FAIL", await File.ReadAllTextAsync(Path.Combine(fixture.Root, "artifacts", "gates", "P1", "gate-report.md"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_step_that_throws_fails_the_gate_with_a_report()
    {
        using var fixture = new GateFixture();
        PhaseRegistry registry = new PhaseRegistry().Add("P1", static () => [new FakeStep("G0", static () => throw new InvalidOperationException("exploded"))]);

        int exit = await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);

        Assert.Equal(GateRunner.ExitFailed, exit);
        using JsonDocument report = ReadReport(fixture);
        Assert.Contains("exploded", report.RootElement.GetProperty("steps")[0].GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_every_step_passes_the_gate_exits_0_and_writes_both_reports()
    {
        using var fixture = new GateFixture();
        PhaseRegistry registry = new PhaseRegistry().Add("P1", static () => [FakeStep.Passing("G0"), FakeStep.Passing("G1")]);

        int exit = await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);

        Assert.Equal(GateRunner.ExitPassed, exit);
        using JsonDocument report = ReadReport(fixture);
        Assert.True(report.RootElement.GetProperty("passed").GetBoolean());
        Assert.Equal("P1", report.RootElement.GetProperty("phase").GetString());
        string markdown = await File.ReadAllTextAsync(Path.Combine(fixture.Root, "artifacts", "gates", "P1", "gate-report.md"), Ct);
        Assert.Contains("| G0 | fake G0 | PASS |", markdown, StringComparison.Ordinal);
        Assert.Contains("| G1 | fake G1 | PASS |", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_gate_of_a_later_phase_runs_every_earlier_phases_steps_first()
    {
        using var fixture = new GateFixture();
        FakeStep one = FakeStep.Passing("G0");
        FakeStep two = FakeStep.Passing("P2-G5");
        PhaseRegistry registry = new PhaseRegistry().Add("P1", () => [one]).Add("P2", () => [two]);

        Assert.Equal([one], registry.StepsFor("P1"));
        Assert.Equal([one, two], registry.StepsFor("P2"));
        Assert.Empty(registry.StepsFor("P3"));
        Assert.Equal(0, await fixture.NewRunner(registry).RunAsync("P2", release: false, Ct));
        Assert.True(one.Ran && two.Ran);
    }

    [Fact]
    public async Task Release_only_steps_run_only_with_the_release_flag()
    {
        using var fixture = new GateFixture();
        FakeStep always = FakeStep.Passing("G0");
        FakeStep releaseOnly = FakeStep.Passing("G11", releaseOnly: true);
        PhaseRegistry registry = new PhaseRegistry().Add("P1", () => [always, releaseOnly]);

        await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);
        bool ranWithoutFlag = releaseOnly.Ran;
        await fixture.NewRunner(registry).RunAsync("P1", release: true, Ct);

        Assert.False(ranWithoutFlag);
        Assert.True(releaseOnly.Ran);
    }

    [Fact]
    public async Task Each_run_starts_from_an_empty_artifact_directory()
    {
        using var fixture = new GateFixture();
        string stale = fixture.Write(Path.Combine("artifacts", "gates", "P1", "stale.txt"), "old");
        PhaseRegistry registry = new PhaseRegistry().Add("P1", static () => [FakeStep.Passing("G0")]);

        await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);

        Assert.False(File.Exists(stale));
    }

    [Fact]
    public async Task Measurements_written_by_performance_tests_appear_in_the_report()
    {
        using var fixture = new GateFixture();
        PhaseRegistry registry = new PhaseRegistry().Add("P1", () => [new FakeStep("G5", () =>
        {
            fixture.Write(Path.Combine("artifacts", "perf", "P1-journal.txt"), "append_p95_ms=2.317\nnot a measurement\nappend_p95_ms=2.500\n");
            return StepVerdict.Pass("measured");
        })]);
        fixture.Write(Path.Combine("artifacts", "perf", "stale.txt"), "stale=1\n");

        await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);

        using JsonDocument report = ReadReport(fixture);
        JsonElement measurements = report.RootElement.GetProperty("measurements");
        Assert.Equal("2.500", measurements.GetProperty("append_p95_ms").GetString());
        Assert.False(measurements.TryGetProperty("stale", out _));
    }

    [Fact]
    public void The_phase_one_gate_has_the_steps_of_the_plan_in_order()
    {
        string[] ids = [.. PhaseRegistry.CreateDefault().StepsFor("P1").Select(static step => step.Id)];

        Assert.Equal(["G0", "G1", "G2", "G3", "G4", "G5", "G5", "G5", "G5", "G6", "G7", "G8", "G9", "G10"], ids, StringComparer.Ordinal);
        Assert.DoesNotContain(PhaseRegistry.CreateDefault().StepsFor("P1"), static step => step.ReleaseOnly);
    }

    [Fact]
    public void The_phase_two_gate_runs_phase_one_then_its_own_steps_and_closes_once()
    {
        string[] ids = [.. PhaseRegistry.CreateDefault().StepsFor("P2").Select(static step => step.Id)];
        string[] titles = [.. PhaseRegistry.CreateDefault().StepsFor("P2").Select(static step => step.Title)];

        Assert.Equal(["G0", "G1", "G2", "G3", "G4", "G5", "G5", "G5", "G5", "G6", "G7", "G5", "G5", "G7", "G6", "G8", "G9", "G10"], ids, StringComparer.Ordinal);
        Assert.Equal(["tests Ag1.Security.Windows.Tests", "tests Ag1.Probe.Tests", "AOT ag1s-probe", "containment probes"], titles[11..15], StringComparer.Ordinal);
    }

    [Fact]
    public void The_phase_three_gate_runs_the_earlier_phases_then_its_own_steps_and_closes_once()
    {
        string[] ids = [.. PhaseRegistry.CreateDefault().StepsFor("P3").Select(static step => step.Id)];
        string[] titles = [.. PhaseRegistry.CreateDefault().StepsFor("P3").Select(static step => step.Title)];

        Assert.Equal(
            ["G0", "G1", "G2", "G3", "G4", "G5", "G5", "G5", "G5", "G6", "G7", "G5", "G5", "G7", "G6", "G5", "G5", "G5", "G5", "G5", "G7", "G6", "G8", "G9", "G10"],
            ids,
            StringComparer.Ordinal);
        Assert.Equal(
            ["tests Ag1.Tools.Tests", "tests Ag1.ToolHost.Tests", "tests Ag1.Kernel.Tests", "tests Ag1.Host.Tests", "tests Ag1.Cli.Tests", "AOT ag1s, ag1s-host, ag1s-toolhost", "first turn and containment through the tool path"],
            titles[15..22],
            StringComparer.Ordinal);
    }

    [Fact]
    public void The_phase_four_gate_runs_the_earlier_phases_then_the_stored_context_checks_and_the_nine_scenarios_and_closes_once()
    {
        IReadOnlyList<GateStep> steps = PhaseRegistry.CreateDefault().StepsFor("P4");

        Assert.Equal(37, steps.Count);
        Assert.Equal(
            ["tests Ag1.Kernel.Tests", "two-build replay", "read path of Host, tool host and client"],
            steps.Skip(22).Take(3).Select(static step => step.Title),
            StringComparer.Ordinal);
        Assert.Equal(
            Enumerable.Range(1, 9).Select(static scenario => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"scenario S{scenario}")),
            steps.Skip(25).Take(9).Select(static step => step.Title),
            StringComparer.Ordinal);
        Assert.All(steps.Skip(22).Take(12), static step => Assert.Equal("G6", step.Id));
        Assert.Equal(["G8", "G9", "G10"], steps.Skip(34).Select(static step => step.Id), StringComparer.Ordinal);
    }

    [Fact]
    public void The_phase_five_gate_runs_the_phase_four_gate_then_the_providers_tests_and_the_fuzz_corpus_and_closes_as_every_gate_does()
    {
        IReadOnlyList<GateStep> four = PhaseRegistry.CreateDefault().StepsFor("P4");
        IReadOnlyList<GateStep> five = PhaseRegistry.CreateDefault().StepsFor("P5");

        // Plan revisions 61, C5, 67, C4, and 69, C5: P4's 34 phase steps, the providers' tests, the replay of the fuzz
        // corpus, the release-only guided fuzzing, then the three closing steps; 39 steps without --release.
        Assert.Equal(40, five.Count);
        Assert.Equal(39, five.Count(static step => !step.ReleaseOnly));
        Assert.Equal(four.Take(34).Select(static step => step.Title), five.Take(34).Select(static step => step.Title), StringComparer.Ordinal);
        Assert.Equal(("G5", "tests Ag1.Providers.Tests"), (five[34].Id, five[34].Title));
        Assert.Equal(("G5", "tests Ag1.Fuzz"), (five[35].Id, five[35].Title));
        Assert.Equal(("G5", "guided fuzzing", true), (five[36].Id, five[36].Title, five[36].ReleaseOnly));
        Assert.Equal(["G8", "G9", "G10"], five.Skip(37).Select(static step => step.Id), StringComparer.Ordinal);
        Assert.DoesNotContain(four, static step => step.ReleaseOnly);
        Assert.Equal(90, PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4", "P5"])["Ag1.Providers"]);
        Assert.DoesNotContain("Ag1.Providers", PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4"]).Keys, StringComparer.Ordinal);
    }

    [Fact]
    public void The_phase_six_gate_runs_the_phase_five_gate_then_the_desktops_build_its_tests_and_its_cold_start_and_closes_as_every_gate_does()
    {
        IReadOnlyList<GateStep> five = PhaseRegistry.CreateDefault().StepsFor("P5");
        IReadOnlyList<GateStep> six = PhaseRegistry.CreateDefault().StepsFor("P6");

        // Plan revision 102, C46: P5's 37 phase steps, the desktop in Release and a separate Debug probe build, the view models' and the UI tests, the cold
        // start alone, then the three closing steps.
        Assert.Equal(45, six.Count);
        Assert.Equal("Release", Assert.IsType<BuildStep>(six[37]).Configuration, StringComparer.Ordinal);
        Assert.Equal("Debug", Assert.IsType<BuildStep>(six[38]).Configuration, StringComparer.Ordinal);
        Assert.Equal(five.Take(37).Select(static step => step.Title), six.Take(37).Select(static step => step.Title), StringComparer.Ordinal);
        Assert.Equal(
            [("G2", "build Ag1.Desktop"), ("G2", "build desktop UI probes"), ("G5", "tests Ag1.Desktop.Tests"), ("G5", "tests Ag1.Desktop.UiTests"), ("G7", "cold start")],
            six.Skip(37).Take(5).Select(static step => (step.Id, step.Title)));
        Assert.Equal(["G8", "G9", "G10"], six.Skip(42).Select(static step => step.Id), StringComparer.Ordinal);
        Assert.Equal(80, PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4", "P5", "P6"])["Ag1.Desktop.Presentation"]);
        Assert.DoesNotContain("Ag1.Desktop.Presentation", PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4", "P5"]).Keys, StringComparer.Ordinal);
    }

    [Fact]
    public void The_gate_collects_all_desktop_screenshots_in_its_own_folders()
    {
        using var fixture = new GateFixture();
        GateContext context = fixture.NewContext("P8");
        TestStep desktop = Assert.IsType<TestStep>(Assert.Single(PhaseRegistry.CreateDefault().StepsFor("P8"), static step => string.Equals(step.Title, "tests Ag1.Desktop.UiTests", StringComparison.Ordinal)));
        Assert.NotNull(desktop.Environment);
        IReadOnlyDictionary<string, string> folders = desktop.Environment(context);
        Assert.Equal(["AG1_APPROVAL_OUT", "AG1_KEEP_SERVER_OUT", "AG1_MEMORY_OUT", "AG1_PREVIEW_TABS_OUT"], folders.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(4, folders.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(folders.Values, folder => Assert.StartsWith(Path.Combine(context.GateDirectory, "screenshots") + Path.DirectorySeparatorChar, folder, StringComparison.Ordinal));
    }

    [Fact]
    public void The_phase_seven_gate_runs_the_phase_six_gate_then_the_mcp_tests_and_g6_p7_and_closes_as_every_gate_does()
    {
        IReadOnlyList<GateStep> six = PhaseRegistry.CreateDefault().StepsFor("P6");
        IReadOnlyList<GateStep> seven = PhaseRegistry.CreateDefault().StepsFor("P7");

        // Plan revision 118, C17: P6's 42 phase steps, the MCP client's tests and G6-P7, then the three closing steps.
        Assert.Equal(47, seven.Count);
        Assert.Equal(six.Take(42).Select(static step => step.Title), seven.Take(42).Select(static step => step.Title), StringComparer.Ordinal);
        Assert.Equal([("G5", "tests Ag1.Mcp.Tests"), ("G6", "G6-P7 injection and containment")], seven.Skip(42).Take(2).Select(static step => (step.Id, step.Title)));
        Assert.Equal(["G8", "G9", "G10"], seven.Skip(44).Select(static step => step.Id), StringComparer.Ordinal);
        Assert.Equal(85, PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4", "P5", "P6", "P7"])["Ag1.Mcp"]);
        Assert.DoesNotContain("Ag1.Mcp", PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4", "P5", "P6"]).Keys, StringComparer.Ordinal);
    }

    [Fact]
    public void The_phase_eight_gate_runs_the_phase_seven_gate_then_the_exam_and_closes_as_every_gate_does()
    {
        IReadOnlyList<GateStep> seven = PhaseRegistry.CreateDefault().StepsFor("P7");
        IReadOnlyList<GateStep> eight = PhaseRegistry.CreateDefault().StepsFor("P8");

        // Run the setup, bundle and UI suites before the install test and the exam that cites it,
        // the exam, the documentation, the release package (release only), then the three closing steps.
        Assert.Equal(54, eight.Count);
        Assert.Equal(seven.Take(44).Select(static step => step.Title), eight.Take(44).Select(static step => step.Title), StringComparer.Ordinal);
        Assert.Equal(
            ["tests Ag1.Setup.Tests", "tests Ag1.Setup.Bundle.Tests", "tests Ag1.Setup.UiTests"],
            eight.Skip(44).Take(3).Select(static step => step.Title), StringComparer.Ordinal);
        Assert.Equal(("G15", "install and uninstall in an isolated profile", false), (eight[47].Id, eight[47].Title, eight[47].ReleaseOnly));
        Assert.Equal(("G12", "product acceptance exam", false), (eight[48].Id, eight[48].Title, eight[48].ReleaseOnly));
        Assert.Equal(("G14", "documentation truthfulness", false), (eight[49].Id, eight[49].Title, eight[49].ReleaseOnly));
        Assert.Equal(("G13", "release package", true), (eight[50].Id, eight[50].Title, eight[50].ReleaseOnly));
        Assert.Equal(["G8", "G9", "G10"], eight.Skip(51).Select(static step => step.Id), StringComparer.Ordinal);
    }

    [Fact]
    public void The_exam_names_every_id_of_section_11_once_and_passes_none_on_a_gap()
    {
        string[] expected =
        [
            .. Enumerable.Range(1, 7).Select(static index => "EX-A" + index),
            .. Enumerable.Range(1, 12).Select(static index => "EX-B" + index),
            .. Enumerable.Range(1, 5).Select(static index => "EX-C" + index),
            .. Enumerable.Range(1, 5).Select(static index => "EX-D" + index),
        ];
        Assert.Equal(expected, Exam.Items.Select(static item => item.Id), StringComparer.Ordinal);
        Assert.All(Exam.Items, static item => Assert.True(item.Gap is null != (item.Evidence.Count == 0), item.Id));

        string report = ExamStep.Report([.. Exam.Items.Select(static item => (item, item.Gap is null, item.Gap ?? "ran"))]);
        Assert.Contains("## Section A", report, StringComparison.Ordinal);
        Assert.Contains("| EX-A1 | a goal over three simulated days and three Host restarts | PASS |", report, StringComparison.Ordinal);
        Assert.Contains("| EX-A7 | a cache-stable session of 300 requests over both protocols with restarts and a model switch | PASS |", report, StringComparison.Ordinal);
        Assert.Contains("| EX-C4 | T4 without approval, with approval, headless | PASS |", report, StringComparison.Ordinal);
        var gap = new ExamItem("missing", "A", "uncovered scenario", [], "no tests");
        Assert.Contains("| missing | uncovered scenario | FAIL | no tests |", ExamStep.Report([(gap, false, gap.Gap!)]), StringComparison.Ordinal);
        Assert.Contains("| EX-C1 | the probe matrix in T1, T2 and T3 | PASS |", report, StringComparison.Ordinal);
    }

    [Fact]
    public void The_closing_steps_come_once_after_every_phase_and_are_told_which_phases_they_close()
    {
        FakeStep one = FakeStep.Passing("G0");
        FakeStep two = FakeStep.Passing("P2-G5");
        FakeStep closing = FakeStep.Passing("G10");
        var told = new List<string>();
        PhaseRegistry registry = new PhaseRegistry().Add("P1", () => [one]).Add("P2", () => [two]).CloseWith(phases =>
        {
            told.Add(string.Join('+', phases));
            return [closing];
        });

        Assert.Equal([one, closing], registry.StepsFor("P1"));
        Assert.Equal([one, two, closing], registry.StepsFor("P2"));
        Assert.Empty(registry.StepsFor("P3"));
        Assert.Equal(["P1", "P1+P2"], told, StringComparer.Ordinal);
    }

    [Fact]
    public void Each_phase_adds_its_coverage_thresholds_to_those_before_it()
    {
        IReadOnlyDictionary<string, double> one = PhaseRegistry.CoverageThresholds(["P1"]);
        IReadOnlyDictionary<string, double> two = PhaseRegistry.CoverageThresholds(["P1", "P2"]);

        Assert.Equal(["Ag1.Analyzers", "Ag1.Contracts", "Ag1.Domain", "Ag1.Journal"], one.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        IReadOnlyDictionary<string, double> three = PhaseRegistry.CoverageThresholds(["P1", "P2", "P3"]);
        Assert.Equal(80, two["Ag1.Security.Windows"]);
        Assert.All(one, threshold => Assert.Equal(threshold.Value, two[threshold.Key]));
        Assert.All(two, threshold => Assert.Equal(threshold.Value, three[threshold.Key]));
        Assert.Equal((85, 85, 75, 75, 75), (three["Ag1.Kernel"], three["Ag1.Tools"], three["ag1s-toolhost"], three["ag1s-host"], three["ag1s"]));
        Assert.DoesNotContain("Ag1.Kernel", two.Keys, StringComparer.Ordinal);

        // AC-4.22 (plan revision 57): the Kernel namespaces P4 created, and the context compiler's at 90 %.
        IReadOnlyDictionary<string, double> four = PhaseRegistry.CoverageThresholds(["P1", "P2", "P3", "P4"]);
        Assert.All(three, threshold => Assert.Equal(threshold.Value, four[threshold.Key]));
        Assert.Equal(90, four["Ag1.Kernel.Context"]);
        Assert.All((string[])["Episodes", "Goals", "Memory", "Subagents", "Undo", "Verification"], created => Assert.Equal(85, four["Ag1.Kernel." + created]));
        Assert.Equal(three.Count + 7, four.Count);
        Assert.DoesNotContain("Ag1.Kernel.Context", three.Keys, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_step_command_is_recorded_with_its_exit_code_duration_and_output_file()
    {
        using var fixture = new GateFixture();
        PhaseRegistry registry = new PhaseRegistry().Add("P1", static () => [new EchoStep()]);

        await fixture.NewRunner(registry).RunAsync("P1", release: false, Ct);

        using JsonDocument report = ReadReport(fixture);
        JsonElement command = report.RootElement.GetProperty("steps")[0].GetProperty("commands")[0];
        Assert.Equal("cmd /c \"echo hello gate & exit 3\"", command.GetProperty("commandLine").GetString());
        Assert.Equal(3, command.GetProperty("exitCode").GetInt32());
        string output = Path.Combine(fixture.Root, command.GetProperty("outputFile").GetString()!);
        Assert.Contains("hello gate", await File.ReadAllTextAsync(output, Ct), StringComparison.Ordinal);
        JsonElement artifact = Assert.Single(report.RootElement.GetProperty("artifacts").EnumerateArray());
        Assert.Equal(64, artifact.GetProperty("sha256").GetString()!.Length);
    }

    private static JsonDocument ReadReport(GateFixture fixture) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(fixture.Root, "artifacts", "gates", "P1", "gate-report.json")));

    private sealed class EchoStep : GateStep
    {
        public override string Id => "G0";

        public override string Title => "echo";

        public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
        {
            CommandResult result = await context.RunAsync(new CommandSpec("cmd", ["/c", "echo hello gate & exit 3"], "echo"), cancellationToken);
            return result.ExitCode == 3 ? StepVerdict.Pass("exit code observed") : StepVerdict.Fail("unexpected exit code");
        }
    }
}
