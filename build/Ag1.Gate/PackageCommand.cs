using System.Globalization;
using Ag1.Gate.Steps;

namespace Ag1.Gate;

/// <summary>
/// <c>package --out &lt;dir&gt;</c>: the release payload, made as G13 makes it, for <c>build/Install-Local.ps1</c>. The desktop and
/// the setup window (<c>ag1s-setup.exe</c>, at the payload's top) are restored and built in Release (G1, G2), <c>ag1s-probe</c>, <c>ag1s</c>, <c>ag1s-host</c> and <c>ag1s-toolhost</c> are published with
/// Native AOT (G7), and the payload is assembled from them with its manifest. Any step that fails, the build above all, stops it
/// with nothing assembled. Each run replaces the payload and the publish folders, so repeated runs do not grow on disk.
/// </summary>
internal static class PackageCommand
{
    /// <summary>The name the run's logs and publish folders go under: <c>artifacts/gates/package</c>, <c>artifacts/publish/package</c>.</summary>
    public const string RunName = "package";

    /// <summary>Where the payload goes when <c>--out</c> is not given, relative to the repository root.</summary>
    public const string DefaultOutput = "artifacts/install/payload";

    /// <summary>Exit code when a step failed.</summary>
    public const int ExitFailed = 1;

    /// <summary>Exit code when the output folder is not under <c>artifacts</c>.</summary>
    public const int ExitUsage = 2;

    /// <summary>The steps, in order.</summary>
    public static IReadOnlyList<GateStep> Steps() =>
    [
        new RestoreStep("src/Ag1.Desktop/Ag1.Desktop.csproj"),
        new BuildStep("src/Ag1.Desktop/Ag1.Desktop.csproj", "build Ag1.Desktop", "build-desktop"),
        new RestoreStep("src/Ag1.Installer/Ag1.Installer.csproj"),
        new BuildStep("src/Ag1.Installer/Ag1.Installer.csproj", "build ag1s-setup", "build-setup"),
        new ProbePublishStep(),
        new ClientPublishStep(),
    ];

    /// <summary>
    /// The full path of <paramref name="output"/> when it lies inside the repository's <c>artifacts</c> folder, which the run may
    /// empty; null otherwise, so that a mistyped path can never have a folder of the user's deleted.
    /// </summary>
    public static string? Resolve(string repositoryRoot, string output)
    {
        string artifacts = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(repositoryRoot, "artifacts")));
        string resolved = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(repositoryRoot, output)));
        return resolved.StartsWith(artifacts + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? resolved : null;
    }

    /// <summary>Runs the steps, then assembles the payload into <paramref name="output"/>; answers the exit code.</summary>
    public static async Task<int> RunAsync(GateContext context, string output, TextWriter writer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(writer);
        string? payload = Resolve(context.RepositoryRoot, output);
        if (payload is null)
        {
            await writer.WriteLineAsync($"package: the output folder must be inside {Path.Combine(context.RepositoryRoot, "artifacts")}; it was {output}.").ConfigureAwait(false);
            return ExitUsage;
        }

        foreach (GateStep step in Steps())
        {
            StepVerdict verdict = await step.RunAsync(context, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<CommandResult> commands = context.TakeCommands();
            await writer.WriteLineAsync($"{(verdict.Passed ? "PASS" : "FAIL")}  {step.Title}: {verdict.Detail}").ConfigureAwait(false);
            if (!verdict.Passed)
            {
                foreach (CommandResult command in commands.Where(static command => command.ExitCode != 0 || command.HasWarningLine))
                {
                    await writer.WriteLineAsync($"      {command.CommandLine} exited {command.ExitCode.ToString(CultureInfo.InvariantCulture)}; its output is in {command.OutputFile}").ConfigureAwait(false);
                }

                return ExitFailed;
            }
        }

        IReadOnlyList<string> conflicts;
        try
        {
            conflicts = ReleasePackage.Assemble(ReleasePackageStep.Sources(context), payload, context.Ids);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await writer.WriteLineAsync($"FAIL  payload: {exception.Message}").ConfigureAwait(false);
            return ExitFailed;
        }

        IReadOnlyList<string> missing = ReleasePackage.Missing(payload);
        if (conflicts.Count > 0 || missing.Count > 0)
        {
            await writer.WriteLineAsync($"FAIL  payload: {string.Join("; ", [.. conflicts, .. missing.Select(static file => file + " is missing")])}").ConfigureAwait(false);
            return ExitFailed;
        }

        ReleasePackage.WriteManifest(payload);
        int files = Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories).Count();
        await writer.WriteLineAsync($"PASS  payload: {files.ToString(CultureInfo.InvariantCulture)} files with their manifest in {payload}").ConfigureAwait(false);
        return 0;
    }
}
