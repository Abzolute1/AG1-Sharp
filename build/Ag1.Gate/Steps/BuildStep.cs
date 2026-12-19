namespace Ag1.Gate.Steps;

/// <summary>
/// G2: the solution, or one project of it, builds in Release with no warning of any kind (design spec AC-1.01; P6.8's
/// <c>dotnet build src/Ag1.Desktop -c Release</c>, plan revision 102).
/// </summary>
internal sealed class BuildStep : GateStep
{
    private readonly string _target;
    private readonly string _name;

    /// <summary>Creates the step that builds <c>Ag1.slnx</c>.</summary>
    public BuildStep()
        : this("Ag1.slnx", "build", "build")
    {
    }

    /// <summary>Creates the step that builds <paramref name="target"/>, a project or solution path from the repository's root.</summary>
    /// <param name="target">What <c>dotnet build</c> is given.</param>
    /// <param name="title">The step's title.</param>
    /// <param name="name">The name of the command's log.</param>
    public BuildStep(string target, string title, string name)
    {
        _target = target;
        Title = title;
        _name = name;
    }

    /// <summary>The release build is always required. The separate UI probe executable is test only.</summary>
    public string Configuration { get; init; } = "Release";

    public override string Id => "G2";

    public override string Title { get; }

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        CommandResult build = await context.RunAsync(
            CommandSpec.Dotnet(_name, "build", _target, "-c", Configuration, "--no-restore"),
            cancellationToken).ConfigureAwait(false);
        if (build.ExitCode != 0)
        {
            return StepVerdict.Fail($"build exited {build.ExitCode}");
        }

        return build.HasWarningLine
            ? StepVerdict.Fail("the build output contains a warning")
            : StepVerdict.Pass("0 errors, 0 warnings");
    }
}
