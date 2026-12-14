namespace Ag1.Gate.Steps;

/// <summary>
/// G4: the analyzer canary must fail to build and must report every expected diagnostic id. A canary that
/// builds, or that fails without one of the ids, means an analyzer is no longer loaded (design spec AC-1.02).
/// </summary>
internal sealed class CanaryStep : GateStep
{
    private readonly string[] _expectedIds;

    public CanaryStep(params string[] expectedIds) => _expectedIds = expectedIds;

    public override string Id => "G4";

    public override string Title => "analyzer canary";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        CommandResult build = await context.RunAsync(
            CommandSpec.Dotnet("canary", "build", "tests/Ag1.AnalyzerCanary/Ag1.AnalyzerCanary.csproj", "-c", "Release"),
            cancellationToken).ConfigureAwait(false);
        if (build.ExitCode == 0)
        {
            return StepVerdict.Fail("the canary built; it must not");
        }

        string[] missing = [.. _expectedIds.Where(id => !build.Output.Contains("error " + id, StringComparison.Ordinal))];
        return missing.Length == 0
            ? StepVerdict.Pass($"build failed with all {_expectedIds.Length} expected ids")
            : StepVerdict.Fail("the canary did not report: " + string.Join(", ", missing));
    }
}
