namespace Ag1.Gate.Steps;

/// <summary>
/// G6-P4, one of the nine scripted scenarios of design spec P4.7 (AC-4.21), each a required step of the P4
/// gate. A scenario is the tests of the class <c>Scenarios.P4.S&lt;n&gt;Tests</c> in
/// <c>tests/Ag1.Scenarios.Tests</c>. A scenario that does not exist yet fails its step, and says so: the gate
/// does not pass P4 on the strength of what is there.
/// </summary>
internal sealed class ScenarioStep : GateStep
{
    /// <summary>The test project the scenarios live in.</summary>
    public const string Project = "Ag1.Scenarios.Tests";

    private readonly string _scenario;
    private readonly string _what;
    private readonly TestStep _tests;

    /// <summary>Creates the step of scenario <paramref name="scenario"/> (S1 to S9), which <paramref name="what"/> describes.</summary>
    public ScenarioStep(string scenario, string what)
    {
        _scenario = scenario;
        _what = what;
        _tests = new TestStep("G6", Project, "scenario-" + scenario, coverage: false, "--filter-class", $"{Project}.Scenarios.P4.{scenario}Tests");
    }

    public override string Id => "G6";

    public override string Title => $"scenario {_scenario}";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        if (!File.Exists(Path.Combine(context.RepositoryRoot, "tests", Project, Project + ".csproj")))
        {
            return StepVerdict.Fail($"scenario {_scenario} ({_what}) does not exist yet; P4 is not complete without it");
        }

        StepVerdict verdict = await _tests.RunAsync(context, cancellationToken).ConfigureAwait(false);
        return verdict.Passed ? StepVerdict.Pass($"{_what}: {verdict.Detail}") : StepVerdict.Fail($"scenario {_scenario} ({_what}): {verdict.Detail}");
    }
}
