namespace Ag1.Gate.Steps;

/// <summary>
/// G1: locked-mode restore from the empty offline feed. It succeeds only if every package is already in the
/// local cache and every lock file matches its project, which is what makes the rest of the gate offline.
/// </summary>
internal sealed class RestoreStep : GateStep
{
    private readonly string[] _targets;

    /// <summary>Creates the step.</summary>
    /// <param name="targets">The solution and any project outside it, in order.</param>
    public RestoreStep(params string[] targets) => _targets = targets;

    public override string Id => "G1";

    public override string Title => "restore";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        foreach (string target in _targets)
        {
            CommandResult restore = await context.RunAsync(
                CommandSpec.Dotnet("restore-" + Path.GetFileNameWithoutExtension(target), "restore", target, "--locked-mode", "--source", ChildEnvironment.OfflineFeed),
                cancellationToken).ConfigureAwait(false);
            if (restore.ExitCode != 0)
            {
                return StepVerdict.Fail($"restore of {target} exited {restore.ExitCode}; run the online bootstrap once (dotnet restore Ag1.slnx; dotnet tool restore)");
            }
        }

        return StepVerdict.Pass($"{_targets.Length} locked restores from the empty offline feed");
    }
}
