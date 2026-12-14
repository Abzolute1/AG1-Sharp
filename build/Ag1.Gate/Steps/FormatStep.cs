namespace Ag1.Gate.Steps;

/// <summary>
/// G3: formatting is exactly what <c>dotnet format</c> would produce, and the source tree obeys the structure
/// limits and bans of design spec §10.1 and P1.10 (the text scan).
/// </summary>
internal sealed class FormatStep : GateStep
{
    public override string Id => "G3";

    public override string Title => "format";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        CommandResult format = await context.RunAsync(
            CommandSpec.Dotnet("format", "format", "Ag1.slnx", "--verify-no-changes", "--no-restore"),
            cancellationToken).ConfigureAwait(false);
        if (format.ExitCode != 0)
        {
            return StepVerdict.Fail($"dotnet format would change files (exit {format.ExitCode})");
        }

        IReadOnlyList<string> violations = SourceScan.Run(context.RepositoryRoot);
        if (violations.Count > 0)
        {
            string file = Path.Combine(context.GateDirectory, "source-scan.txt");
            await File.WriteAllLinesAsync(file, violations, cancellationToken).ConfigureAwait(false);
            return StepVerdict.Fail($"{violations.Count} source-scan violations, first: {violations[0]}");
        }

        return StepVerdict.Pass("formatting verified; source scan clean");
    }
}
