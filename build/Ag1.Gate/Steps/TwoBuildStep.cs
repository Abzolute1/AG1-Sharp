using System.Globalization;

namespace Ag1.Gate.Steps;

/// <summary>
/// G6 for phase 4, the two-build replay (design spec AC-4.29, CV-8). Two executables are built from the
/// kernel's sources: one as they are, one with another renderer compiled into the kernel's place and a tool
/// catalog that shows every receipt differently. They share a directory and nothing else. The first writes a
/// session; the second puts every request of it together again from the journal, byte for byte, and goes on
/// with the session; then the first does the same with what the second sent, and the second once more. Last,
/// one byte of what was noted as sent is changed, and the replay must find it.
/// </summary>
internal sealed class TwoBuildStep : GateStep
{
    private static readonly (string Build, string Command)[] Sequence =
        [("This", "write"), ("Later", "replay"), ("Later", "continue"), ("This", "replay"), ("This", "continue"), ("Later", "replay")];

    /// <summary>The same with a session that was compacted (audit 2026-12-02, V2), in a directory of its own.</summary>
    private static readonly (string Build, string Command)[] Compacted =
        [("This", "write-compacted"), ("Later", "replay"), ("Later", "continue"), ("This", "replay"), ("This", "continue"), ("Later", "replay")];

    public override string Id => "G6";

    public override string Title => "two-build replay";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string directory = Path.Combine(context.GateDirectory, "two-build");
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        string compacted = Path.Combine(context.GateDirectory, "two-build-compacted");
        if (Directory.Exists(compacted))
        {
            Directory.Delete(compacted, recursive: true);
        }

        (string Build, string Command, string Directory)[] steps = [.. Sequence.Select(step => (step.Build, step.Command, directory)), .. Compacted.Select(step => (step.Build, step.Command, compacted))];
        for (int at = 0; at < steps.Length; at++)
        {
            (string build, string command, string where) = steps[at];
            CommandResult run = await RunAsync(context, build, command, where, string.Create(CultureInfo.InvariantCulture, $"two-build-{at + 1}"), cancellationToken).ConfigureAwait(false);
            if (run.ExitCode != 0 || !run.Output.Contains($"{command}: ok", StringComparison.Ordinal))
            {
                return StepVerdict.Fail($"step {at + 1} ({Name(build)} {command}) exited {run.ExitCode}: {LastLine(run.Output)}");
            }
        }

        string sent = Path.Combine(directory, "sent.txt");
        string[] lines = await File.ReadAllLinesAsync(sent, cancellationToken).ConfigureAwait(false);
        int requests = lines.Count(static line => line.StartsWith("sha256:", StringComparison.Ordinal));
        byte[] part = Convert.FromBase64String(lines[4]);
        part[part.Length / 2] ^= 1;
        lines[4] = Convert.ToBase64String(part);
        await File.WriteAllTextAsync(sent, string.Join('\n', lines) + "\n", cancellationToken).ConfigureAwait(false);
        CommandResult control = await RunAsync(context, "Later", "replay", directory, "two-build-control", cancellationToken).ConfigureAwait(false);
        return control.ExitCode == 1 && control.Output.Contains("is not, byte for byte, the request that was sent", StringComparison.Ordinal)
            ? StepVerdict.Pass(string.Create(CultureInfo.InvariantCulture, $"two binaries, one compiled with other renderers: each put all {requests} requests of the session, and every request of a compacted session, together again byte for byte, including those the other had sent, and each went on with the history unchanged; a single changed byte was found"))
            : StepVerdict.Fail($"the replay did not notice a changed byte (exit {control.ExitCode}): {LastLine(control.Output)}");
    }

    private static Task<CommandResult> RunAsync(GateContext context, string build, string command, string directory, string name, CancellationToken cancellationToken) =>
        context.RunAsync(CommandSpec.Dotnet(name, "run", "--project", $"tests/Ag1.TwoBuild/{build}/Ag1.TwoBuild.{build}.csproj", "-c", "Release", "--no-build", "--", command, directory), cancellationToken);

    private static string Name(string build) => string.Equals(build, "This", StringComparison.Ordinal) ? "this build" : "the later build";

    private static string LastLine(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "no output";
}
