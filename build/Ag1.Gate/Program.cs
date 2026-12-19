using System.CommandLine;

namespace Ag1.Gate;

/// <summary>
/// The phase gate runner. From the repository root:
/// <c>dotnet run --project build/Ag1.Gate -c Release -- run P&lt;n&gt; [--release] [--keep-going]</c>.
/// </summary>
internal static class Program
{
    private static Task<int> Main(string[] args)
    {
        var phase = new Argument<string>("phase") { Description = "The phase to gate, for example P1. Its gate also runs every earlier phase's steps." };
        var release = new Option<bool>("--release") { Description = "Also run the release-only steps." };
        var keepGoing = new Option<bool>("--keep-going") { Description = "Collect later test results after a failure. The gate still fails and suppresses packaging." };
        var run = new Command("run", "Run the verification gate of a phase.");
        run.Arguments.Add(phase);
        run.Options.Add(release);
        run.Options.Add(keepGoing);
        run.SetAction((parseResult, cancellationToken) => RunAsync(parseResult.GetValue(phase)!, parseResult.GetValue(release), parseResult.GetValue(keepGoing), cancellationToken));

        var output = new Option<string>("--out") { Description = "The folder the payload is made in, inside artifacts; it is replaced.", DefaultValueFactory = static _ => PackageCommand.DefaultOutput };
        var package = new Command("package", "Build and publish what a release ships, and make its payload with the manifest that setup install verifies.");
        package.Options.Add(output);
        package.SetAction((parseResult, cancellationToken) => PackageAsync(parseResult.GetValue(output)!, cancellationToken));

        var root = new RootCommand("AG1 Sharp phase gate runner.");
        root.Subcommands.Add(run);
        root.Subcommands.Add(package);
        return root.Parse(args).InvokeAsync();
    }

    private static async Task<int> PackageAsync(string output, CancellationToken cancellationToken)
    {
        string? repositoryRoot = FindRepositoryRoot(Directory.GetCurrentDirectory());
        if (repositoryRoot is null)
        {
            await Console.Error.WriteLineAsync("gate: run from the repository root (Ag1.slnx was not found).").ConfigureAwait(false);
            return PackageCommand.ExitUsage;
        }

        var process = new ChildProcess(ChildEnvironment.Build(ChildEnvironment.Current(), repositoryRoot), repositoryRoot);
        var context = new GateContext(repositoryRoot, PackageCommand.RunName, release: true, process);
        return await PackageCommand.RunAsync(context, output, Console.Out, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> RunAsync(string phase, bool release, bool keepGoing, CancellationToken cancellationToken)
    {
        string? repositoryRoot = FindRepositoryRoot(Directory.GetCurrentDirectory());
        if (repositoryRoot is null)
        {
            await Console.Error.WriteLineAsync("gate: run from the repository root (Ag1.slnx was not found).").ConfigureAwait(false);
            return GateRunner.ExitUnknownPhase;
        }

        var process = new ChildProcess(ChildEnvironment.Build(ChildEnvironment.Current(), repositoryRoot), repositoryRoot);
        Steps.NativeDesktop? desktop = Steps.NativeDesktop.ForGate(repositoryRoot, phase);
        var runner = new GateRunner(
            string.Equals(phase, "TurnChecks", StringComparison.Ordinal) ? new PhaseRegistry().Add("TurnChecks", static () =>
            [
                new Steps.BuildStep(),
                new Steps.JournalToolStep(),
                new Steps.ProbePublishStep(),
                new Steps.ClientPublishStep(),
                new Steps.FirstTurnStep(),
                new Steps.DocumentationStep(),
                new Steps.InstallStep(),
            ]) : PhaseRegistry.CreateDefault(),
            (gatedPhase, isRelease) => new GateContext(repositoryRoot, gatedPhase, isRelease, process) { Desktop = desktop },
            Console.Out);
        return await runner.RunAsync(phase, release, keepGoing, cancellationToken).ConfigureAwait(false);
    }

    private static string? FindRepositoryRoot(string start)
    {
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Ag1.slnx")))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
