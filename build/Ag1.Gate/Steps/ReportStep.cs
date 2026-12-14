namespace Ag1.Gate.Steps;

/// <summary>G10: the gate report is written and exists. The runner rewrites it at the end so it includes this step.</summary>
internal sealed class ReportStep : GateStep
{
    public override string Id => "G10";

    public override string Title => "report";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        await GateReport.WriteAsync(context, passed: context.Outcomes.All(static outcome => outcome.Passed), cancellationToken).ConfigureAwait(false);
        string json = Path.Combine(context.GateDirectory, GateReport.JsonName);
        string markdown = Path.Combine(context.GateDirectory, GateReport.MarkdownName);
        return File.Exists(json) && File.Exists(markdown)
            ? StepVerdict.Pass($"{context.Relative(json)} and {context.Relative(markdown)} written")
            : StepVerdict.Fail("the gate report was not written");
    }
}
