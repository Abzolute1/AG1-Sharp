using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ag1.Gate;

/// <summary>
/// Writes <c>gate-report.json</c> and <c>gate-report.md</c> (design spec §9.0 rule 5): the step table, the
/// recorded commands, test and coverage results, measurements, and the SHA-256 of every produced artifact.
/// </summary>
internal static class GateReport
{
    public const string JsonName = "gate-report.json";
    public const string MarkdownName = "gate-report.md";

    public static async Task WriteAsync(GateContext context, bool passed, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(context.GateDirectory);
        IReadOnlyList<(string Path, string Sha256)> artifacts = HashArtifacts(context);
        await File.WriteAllBytesAsync(Path.Combine(context.GateDirectory, JsonName), Json(context, passed, artifacts), cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(context.GateDirectory, MarkdownName), Markdown(context, passed, artifacts), cancellationToken).ConfigureAwait(false);
    }

    private static List<(string Path, string Sha256)> HashArtifacts(GateContext context)
    {
        var artifacts = new List<(string, string)>();
        foreach (string directory in new[] { context.GateDirectory, context.PublishDirectory }.Where(Directory.Exists))
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(file);
                if (name is JsonName or MarkdownName)
                {
                    continue;
                }

                using FileStream stream = File.OpenRead(file);
                artifacts.Add((context.Relative(file), Convert.ToHexStringLower(SHA256.HashData(stream))));
            }
        }

        return artifacts;
    }

    private static byte[] Json(GateContext context, bool passed, IReadOnlyList<(string Path, string Sha256)> artifacts)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("phase", context.Phase);
            writer.WriteBoolean("passed", passed);
            writer.WriteBoolean("release", context.Release);
            writer.WriteStartArray("steps");
            foreach (StepOutcome step in context.Outcomes)
            {
                writer.WriteStartObject();
                writer.WriteString("id", step.Id);
                writer.WriteString("title", step.Title);
                writer.WriteBoolean("passed", step.Passed);
                writer.WriteNumber("seconds", Math.Round(step.Duration.TotalSeconds, 1));
                writer.WriteString("detail", step.Detail);
                writer.WriteStartArray("commands");
                foreach (CommandResult command in step.Commands)
                {
                    writer.WriteStartObject();
                    writer.WriteString("commandLine", command.CommandLine);
                    writer.WriteNumber("exitCode", command.ExitCode);
                    writer.WriteNumber("seconds", Math.Round(command.Duration.TotalSeconds, 2));
                    writer.WriteString("outputFile", context.Relative(command.OutputFile));
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteResults(writer, context);
            writer.WriteStartArray("artifacts");
            foreach ((string path, string sha256) in artifacts)
            {
                writer.WriteStartObject();
                writer.WriteString("path", path);
                writer.WriteString("sha256", sha256);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void WriteResults(Utf8JsonWriter writer, GateContext context)
    {
        writer.WriteStartArray("tests");
        foreach (TestRunSummary run in context.TestRuns)
        {
            writer.WriteStartObject();
            writer.WriteString("project", run.Project);
            writer.WriteNumber("total", run.Total);
            writer.WriteNumber("passed", run.Passed);
            writer.WriteNumber("failed", run.Failed);
            writer.WriteNumber("skipped", run.Skipped);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartObject("coverage");
        foreach (KeyValuePair<string, double> assembly in context.Coverage)
        {
            writer.WriteNumber(assembly.Key, Math.Round(assembly.Value, 1));
        }

        writer.WriteEndObject();
        writer.WriteStartObject("measurements");
        foreach (KeyValuePair<string, string> measurement in context.Measurements)
        {
            writer.WriteString(measurement.Key, measurement.Value);
        }

        writer.WriteEndObject();
    }

    private static string Markdown(GateContext context, bool passed, IReadOnlyList<(string Path, string Sha256)> artifacts)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"# Gate report {context.Phase}\n\n");
        text.Append(CultureInfo.InvariantCulture, $"Result: **{(passed ? "PASS" : "FAIL")}**{(context.Release ? " (release)" : string.Empty)}\n\n");
        text.Append("## Steps\n\n| Step | Name | Result | Seconds | Evidence |\n|---|---|---|---|---|\n");
        foreach (StepOutcome step in context.Outcomes)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {step.Id} | {step.Title} | {(step.Passed ? "PASS" : "FAIL")} | {step.Duration.TotalSeconds:F1} | {Cell(step.Detail)} |\n");
        }

        text.Append("\n## Commands\n\n| Step | Command | Exit | Seconds | Output |\n|---|---|---|---|---|\n");
        foreach (StepOutcome step in context.Outcomes)
        {
            foreach (CommandResult command in step.Commands)
            {
                text.Append(CultureInfo.InvariantCulture, $"| {step.Id} | `{Cell(command.CommandLine)}` | {command.ExitCode} | {command.Duration.TotalSeconds:F2} | {context.Relative(command.OutputFile)} |\n");
            }
        }

        text.Append("\n## Tests\n\n| Project | Total | Passed | Failed | Skipped |\n|---|---|---|---|---|\n");
        foreach (TestRunSummary run in context.TestRuns)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {run.Project} | {run.Total} | {run.Passed} | {run.Failed} | {run.Skipped} |\n");
        }

        text.Append("\n## Line coverage\n\n| Assembly | Percent |\n|---|---|\n");
        foreach (KeyValuePair<string, double> assembly in context.Coverage)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {assembly.Key} | {assembly.Value:F1} |\n");
        }

        text.Append("\n## Measurements\n\n| Name | Value |\n|---|---|\n");
        foreach (KeyValuePair<string, string> measurement in context.Measurements)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {measurement.Key} | {Cell(measurement.Value)} |\n");
        }

        text.Append("\n## Artifacts\n\n| Path | SHA-256 |\n|---|---|\n");
        foreach ((string path, string sha256) in artifacts)
        {
            text.Append(CultureInfo.InvariantCulture, $"| {path} | {sha256} |\n");
        }

        return text.ToString();
    }

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace('\n', ' ');
}
