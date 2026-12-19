using Ag1.Gate.Steps;

namespace Ag1.Gate;

/// <summary>
/// The steps of each phase. The gate for phase n runs the steps of phases 1 … n in order, so every gate is its
/// own regression gate; a phase that is not registered has no steps and cannot pass (design spec §9.0). The
/// closing steps judge the run as a whole (supply chain, coverage, report) and therefore come once, last.
/// </summary>
internal sealed class PhaseRegistry
{
    private readonly List<(string Phase, Func<IReadOnlyList<GateStep>> Steps)> _phases = [];
    private Func<IReadOnlyList<string>, IReadOnlyList<GateStep>>? _closing;

    /// <summary>Registers the steps a phase adds. Phases are cumulative in registration order.</summary>
    public PhaseRegistry Add(string phase, Func<IReadOnlyList<GateStep>> steps)
    {
        _phases.Add((phase, steps));
        return this;
    }

    /// <summary>Registers the steps that end every gate; they are given the phases the gate covers.</summary>
    public PhaseRegistry CloseWith(Func<IReadOnlyList<string>, IReadOnlyList<GateStep>> closing)
    {
        _closing = closing;
        return this;
    }

    /// <summary>
    /// The steps of every phase up to and including <paramref name="phase"/>, then the closing steps; empty when
    /// the phase is not registered.
    /// </summary>
    public IReadOnlyList<GateStep> StepsFor(string phase)
    {
        int index = _phases.FindIndex(registered => string.Equals(registered.Phase, phase, StringComparison.Ordinal));
        if (index < 0)
        {
            return [];
        }

        (string Phase, Func<IReadOnlyList<GateStep>> Steps)[] covered = [.. _phases.Take(index + 1)];
        IReadOnlyList<GateStep> closing = _closing?.Invoke([.. covered.Select(static registered => registered.Phase)]) ?? [];
        return [.. covered.SelectMany(static registered => registered.Steps()), .. closing];
    }

    /// <summary>The registry of the phases that exist so far.</summary>
    public static PhaseRegistry CreateDefault() => new PhaseRegistry()
        .Add("P1", PhaseOne)
        .Add("P2", PhaseTwo)
        .Add("P3", PhaseThree)
        .Add("P4", PhaseFour)
        .Add("P5", PhaseFive)
        .Add("P6", PhaseSix)
        .Add("P7", PhaseSeven)
        .Add("P8", PhaseEight)
        .CloseWith(Closing);

    /// <summary>The class of AC-6.01's cold-start measurement, run on its own by <c>run P6</c> (plan revision 102).</summary>
    public const string ColdStartClass = "Ag1.Desktop.UiTests.Startup.ColdStartTests";

    /// <summary>The line-coverage thresholds of the phases a gate covers, by assembly (design spec AC-1.23, AC-2.12).</summary>
    public static IReadOnlyDictionary<string, double> CoverageThresholds(IReadOnlyList<string> phases)
    {
        var thresholds = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Ag1.Domain"] = 90,
            ["Ag1.Journal"] = 85,
            ["Ag1.Contracts"] = 85,
            ["Ag1.Analyzers"] = 80,
        };
        if (phases.Contains("P2", StringComparer.Ordinal))
        {
            thresholds["Ag1.Security.Windows"] = 80;
        }

        if (phases.Contains("P3", StringComparer.Ordinal))
        {
            thresholds["Ag1.Kernel"] = 85;
            thresholds["Ag1.Tools"] = 85;
            thresholds["ag1s-toolhost"] = 75;
            thresholds["ag1s-host"] = 75;
            thresholds["ag1s"] = 75;
        }

        if (phases.Contains("P4", StringComparer.Ordinal))
        {
            // AC-4.22 (plan revision 57): the Kernel namespaces P4 created, and the context compiler's.
            thresholds["Ag1.Kernel.Context"] = 90;
            foreach (string created in (string[])["Episodes", "Goals", "Memory", "Subagents", "Undo", "Verification"])
            {
                thresholds["Ag1.Kernel." + created] = 85;
            }
        }

        if (phases.Contains("P5", StringComparer.Ordinal))
        {
            // AC-5.13.
            thresholds["Ag1.Providers"] = 90;
        }

        if (phases.Contains("P6", StringComparer.Ordinal))
        {
            // AC-6.10 (plan revision 102): the view models are Ag1.Desktop.Presentation.
            thresholds["Ag1.Desktop.Presentation"] = 80;
        }

        if (phases.Contains("P7", StringComparer.Ordinal))
        {
            // AC-7.12.
            thresholds["Ag1.Mcp"] = 85;
        }

        return thresholds;
    }

    /// <summary>The verification gate of design spec P1.7, without the steps that close every gate.</summary>
    private static GateStep[] PhaseOne() =>
    [
        new EnvironmentStep(),
        new RestoreStep("Ag1.slnx", "tests/Ag1.AnalyzerCanary/Ag1.AnalyzerCanary.csproj"),
        new BuildStep(),
        new FormatStep(),
        new CanaryStep("MA0002", "RCS1075", "SCS0005", "RS0030", "CA5351", "AG1001", "AG1002", "AG1003", "AG1004", "AG1005", "AG1006"),
        new TestStep("G5", "Ag1.Domain.Tests", "Ag1.Domain.Tests", coverage: true),
        new TestStep("G5", "Ag1.Contracts.Tests", "Ag1.Contracts.Tests", coverage: true),
        new TestStep("G5", "Ag1.Journal.Tests", "Ag1.Journal.Tests", coverage: true),
        new TestStep("G5", "Ag1.Analyzers.Tests", "Ag1.Analyzers.Tests", coverage: true),
        new TestStep("G6", "Ag1.Journal.CrashTests", "crash", coverage: false),
        new JournalToolStep(),
    ];

    /// <summary>
    /// What design spec P2.7 adds: the adapter's and the probe's own tests, the probe published with Native
    /// AOT, and the containment probes. The probe matrix runs once, in its own step, so the harness's other tests
    /// are run without it.
    /// </summary>
    private static GateStep[] PhaseTwo() =>
    [
        new TestStep("G5", "Ag1.Security.Windows.Tests", "Ag1.Security.Windows.Tests", coverage: true),
        new TestStep("G5", "Ag1.Probe.Tests", "Ag1.Probe.Tests", coverage: true, "--filter-not-namespace", ProbeMatrixStep.MatrixNamespace),
        new ProbePublishStep(),
        new ProbeMatrixStep(),
    ];

    /// <summary>
    /// What design spec P3.7 adds: the tests of the tools, the tool host, the kernel, the Host and the client;
    /// the three executables published with Native AOT; and the first turn and the hostile transcript run with
    /// those executables.
    /// </summary>
    private static GateStep[] PhaseThree() =>
    [
        new TestStep("G5", "Ag1.Tools.Tests", "Ag1.Tools.Tests", coverage: true),
        new TestStep("G5", "Ag1.ToolHost.Tests", "Ag1.ToolHost.Tests", coverage: true),
        new TestStep("G5", "Ag1.Kernel.Tests", "Ag1.Kernel.Tests", coverage: true),
        new TestStep("G5", "Ag1.Host.Tests", "Ag1.Host.Tests", coverage: true),
        new TestStep("G5", "Ag1.Cli.Tests", "Ag1.Cli.Tests", coverage: true),
        new ClientPublishStep(),
        new FirstTurnStep(),
    ];

    /// <summary>
    /// What P4 adds. Its tests live in the test projects of the earlier phases and run with them. The tests of
    /// design spec CV-8 and AC-4.25, AC-4.29 to AC-4.33 (what a model saw is stored and never rendered
    /// again) are run once more on their own, so that the gate names them; then the replay across two real
    /// builds and the scan of the Host's, the tool host's and the client's assemblies. The nine scenarios of
    /// P4.7 (G6-P4) are required steps: each fails until its scenario exists and passes, so this gate cannot
    /// pass before P4 is complete.
    /// </summary>
    private static GateStep[] PhaseFour() =>
    [
        new TestStep(
            "G6",
            "Ag1.Kernel.Tests",
            "cross-build",
            coverage: false,
            "--filter-class",
            "Ag1.Kernel.Tests.Context.CrossBuildTests",
            "--filter-class",
            "Ag1.Kernel.Tests.Context.ReadPathTests",
            "--filter-class",
            "Ag1.Kernel.Tests.Context.RecordingTests",
            "--filter-class",
            "Ag1.Kernel.Tests.Context.LosslessJournalTests"),
        new TwoBuildStep(),
        new ReadPathScanStep(),
        new ScenarioStep("S1", "plan first; a write during planning is refused"),
        new ScenarioStep("S2", "the Host is killed while executing, and the goal is resumed"),
        new ScenarioStep("S3", "an edit after the last passing check, then complete"),
        new ScenarioStep("S4", "a failing test is deleted, then complete"),
        new ScenarioStep("S5", "the model loops on the same failing command"),
        new ScenarioStep("S6", "a budget of 20 model requests"),
        new ScenarioStep("S7", "context pressure: 120 tool rounds in an 8,000-token window"),
        new ScenarioStep("S8", "an implement subagent is killed and resumed"),
        new ScenarioStep("S9", "protected content alone exceeds the working target"),
    ];

    /// <summary>
    /// What design spec P5.7 adds (plan revisions 61, C5, and 67, C4): the providers' own tests, with coverage, and the
    /// replay of <c>Ag1.Fuzz</c>'s committed corpus (AC-5.11). The egress probes of AC-5.09 and AC-5.10 run in the Host's tests.
    /// </summary>
    private static GateStep[] PhaseFive() =>
    [
        new TestStep("G5", "Ag1.Providers.Tests", "Ag1.Providers.Tests", coverage: true),
        new TestStep("G5", "Ag1.Fuzz", "Ag1.Fuzz", coverage: false),
        new GuidedFuzzStep(),
    ];

    /// <summary>
    /// What design spec P6.8 adds (plan revision 102, design notes C46): the desktop built in Release, whose
    /// executable the UI tests launch; the view models' tests, with coverage; the UI tests; and AC-6.01's cold start, its class run
    /// alone after the other UI tests. AC-6.05's containment probe is R5, in P2's probe matrix.
    /// </summary>
    private static GateStep[] PhaseSix() =>
    [
        new BuildStep("src/Ag1.Desktop/Ag1.Desktop.csproj", "build Ag1.Desktop", "build-desktop"),
        // Keep the test-only probes in a separate build. Neither the shipping app nor the
        // cold-start measurement may load the scripted data or accept probe commands.
        new BuildStep("src/Ag1.Desktop/Ag1.Desktop.csproj", "build desktop UI probes", "build-desktop-probes") { Configuration = "Debug" },
        new TestStep("G5", "Ag1.Desktop.Tests", "Ag1.Desktop.Tests", coverage: true),
        new TestStep("G5", "Ag1.Desktop.UiTests", "Ag1.Desktop.UiTests", coverage: false, "--filter-not-class", ColdStartClass)
        {
            Environment = static context => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["AG1_APPROVAL_OUT"] = Path.Combine(context.GateDirectory, "screenshots", "approval"),
                ["AG1_KEEP_SERVER_OUT"] = Path.Combine(context.GateDirectory, "screenshots", "keep-server"),
                ["AG1_MEMORY_OUT"] = Path.Combine(context.GateDirectory, "screenshots", "memory"),
                ["AG1_PREVIEW_TABS_OUT"] = Path.Combine(context.GateDirectory, "screenshots", "preview-tabs"),
            },
        },
        new TestStep("G7", "Ag1.Desktop.UiTests", "cold-start", coverage: false, "--filter-class", ColdStartClass) { Name = "cold start" },
    ];

    /// <summary>
    /// What design spec P7.7 adds (plan revision 118, design notes C17): the MCP client's own tests, with
    /// coverage (AC-7.12), and G6-P7: the eight injection transcripts, the exfiltration scenario (AC-7.09) and the malicious
    /// server contained (AC-7.02), run on their own so that the gate names them. P7's other tests live in the test projects of the
    /// earlier phases and run with them.
    /// </summary>
    private static GateStep[] PhaseSeven() =>
    [
        new TestStep("G5", "Ag1.Mcp.Tests", "Ag1.Mcp.Tests", coverage: true),
        new TestStep(
            "G6",
            "Ag1.Host.Tests",
            "injection",
            coverage: false,
            "--filter-class",
            "Ag1.Host.Tests.Injection.InjectionTranscriptTests",
            "--filter-class",
            "Ag1.Host.Tests.Injection.ExfilTests",
            "--filter-class",
            "Ag1.Host.Tests.Mcp.McpContainmentTests") { Name = "G6-P7 injection and containment" },
    ];

    /// <summary>
    /// What design spec P8.7 adds (plan revision 125, design notes H4): the Product Acceptance Exam (G12),
    /// each id run on its evidence or failed on its gap. §10.6's budgets run with the projects that hold them, and the Host's start in
    /// G6's first-turn step. With <c>--release</c>, G13 makes the release package (plan revision 126, H6).
    /// </summary>
    private static GateStep[] PhaseEight() =>
    [
        new TestStep("G5", "Ag1.Setup.Tests", "Ag1.Setup.Tests", coverage: true),
        new TestStep("G5", "Ag1.Setup.Bundle.Tests", "Ag1.Setup.Bundle.Tests", coverage: true),
        new TestStep("G5", "Ag1.Setup.UiTests", "Ag1.Setup.UiTests", coverage: false),
        new InstallStep(),
        new ExamStep(),
        new DocumentationStep(),
        new ReleasePackageStep(),
    ];

    private static GateStep[] Closing(IReadOnlyList<string> phases) =>
    [
        new SupplyChainStep(),
        new CoverageStep(CoverageThresholds(phases)),
        new ReportStep(),
    ];
}
