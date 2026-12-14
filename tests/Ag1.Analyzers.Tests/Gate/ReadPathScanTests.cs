using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// Design spec AC-4.33 beyond the kernel, and the required scenario steps of P4.7: the compiled assemblies
/// of the Host, the tool host and the client refer to nothing that words a message for a model; the scan that
/// says so sees such a reference where there is one; and a scenario that does not exist fails its gate step.
/// </summary>
public sealed class ReadPathScanTests
{
    private const string Display = "DisplayOnlyAttribute";

    public static TheoryData<string, string> Scanned => [.. ReadPathScanStep.Scanned.Select(static built => (built.Project, built.Assembly))];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_scan_sees_a_reference_to_a_renderer_and_a_display_mark_where_there_is_one()
    {
        IReadOnlyList<string> kernel = ReferenceScan.Members(Built("Ag1.Kernel", "Ag1.Kernel.dll"));

        Assert.All(ReadPathScanStep.Renderers, renderer => Assert.Contains(renderer, kernel, StringComparer.Ordinal));
        Assert.Contains("Ag1.Contracts.Tools.IToolCatalog::Describe", DisplayOnly(), StringComparer.Ordinal);
        Assert.Contains("Ag1.Contracts.Model.ModelCodec::Describe", DisplayOnly(), StringComparer.Ordinal);
        Assert.Contains("Ag1.Kernel.Turns.AnswerCalls::Summarise", DisplayOnly(), StringComparer.Ordinal);
        Assert.Contains("Ag1.Contracts.Tools.IToolCatalog", ReferenceScan.Types(Built("Ag1.Kernel", "Ag1.Kernel.dll")), StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Scanned))]
    public void An_executable_outside_the_kernel_refers_to_nothing_that_words_a_message(string project, string assembly)
    {
        string path = Built(project, assembly);

        Assert.Empty(ReadPathScanStep.Judge(ReferenceScan.Members(path), ReferenceScan.Types(path), DisplayOnly()));
        Assert.NotEmpty(ReferenceScan.Members(path));
    }

    [Fact]
    public void A_reference_to_a_renderer_to_display_or_to_an_inner_type_of_the_kernel_is_named()
    {
        IReadOnlyList<string> problems = ReadPathScanStep.Judge(
            ["Ag1.Contracts.Tools.IToolCatalog::Render", "Ag1.Contracts.Tools.IToolCatalog::TryPrepare", "Ag1.Contracts.Model.ModelCodec::Describe"],
            ["Ag1.Kernel.Context.Recorded.ContextReplay", "Ag1.Kernel.Context.Compiler.CompilerOptions", "Ag1.Kernel.Turns.TurnResult", "Ag1.Kernel.Sessions.SessionActor", "Ag1.Kernel.Execution.ToolResultResolver"],
            ["Ag1.Contracts.Model.ModelCodec::Describe"]);

        Assert.Equal(
            [
                "refers to the renderer Ag1.Contracts.Tools.IToolCatalog::Render",
                "refers to Ag1.Contracts.Model.ModelCodec::Describe, which is display for a person",
                "refers to the kernel's inner type Ag1.Kernel.Context.Recorded.ContextReplay",
                "refers to the kernel's inner type Ag1.Kernel.Execution.ToolResultResolver",
            ],
            problems,
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_step_passes_on_what_this_repository_builds()
    {
        var context = new GateContext(RepositoryRoot.Path, "P4", release: false, new ChildProcess(ChildEnvironment.Build(ChildEnvironment.Current(), RepositoryRoot.Path), RepositoryRoot.Path));

        StepVerdict verdict = await new ReadPathScanStep().RunAsync(context, Ct);

        Assert.True(verdict.Passed, verdict.Detail);
    }

    [Fact]
    public async Task A_scenario_that_does_not_exist_yet_fails_its_step_and_says_so()
    {
        using var fixture = new GateFixture();
        var step = new ScenarioStep("S3", "an edit after the last passing check, then complete");

        StepVerdict verdict = await step.RunAsync(fixture.NewContext("P4"), Ct);

        Assert.False(verdict.Passed);
        Assert.Equal(("G6", "scenario S3"), (step.Id, step.Title));
        Assert.Contains("scenario S3 (an edit after the last passing check, then complete) does not exist yet", verdict.Detail, StringComparison.Ordinal);
    }

    private static string[] DisplayOnly() =>
    [
        .. ReferenceScan.Marked(Built("Ag1.Contracts", "Ag1.Contracts.dll"), Display),
        .. ReferenceScan.Marked(Built("Ag1.Kernel", "Ag1.Kernel.dll"), Display),
        .. ReferenceScan.Marked(Built("Ag1.Tools", "Ag1.Tools.dll"), Display),
    ];

    /// <summary>The newest build of an assembly of this repository.</summary>
    private static string Built(string project, string assembly) =>
        Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Path, "src", project, "bin"), assembly, SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
}
