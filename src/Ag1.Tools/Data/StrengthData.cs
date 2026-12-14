using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.Tools.Data;

/// <summary>
/// How a strength check ended (2026-12-10): what <see cref="ShellData"/> says of a command, for the report it wrote, and what it measured.
/// <c>OutputSha256</c> and <c>OutputBytes</c> cover the whole report; <c>Tail</c> is its end, which holds the end of the unchanged copy's
/// test output when the tests failed there.
/// </summary>
/// <param name="Shell">The verifier.</param>
/// <param name="ExitCode">0 when the tests caught enough of enough changes; 1 otherwise.</param>
/// <param name="TimedOut">Always false: a check stopped at its time limit reports what it measured, as failed.</param>
/// <param name="OutputLimit">Always false.</param>
/// <param name="OutputBytes">How many bytes the report has.</param>
/// <param name="OutputSha256">The digest of the report.</param>
/// <param name="Tail">The end of the report.</param>
/// <param name="Strength">What it measured.</param>
/// <param name="Skill">
/// The skill the check was told the session's model is given for making tests notice changes (skills of 2026-12-10): a failed check whose
/// tests did not notice changes ends its paragraph of them with one sentence telling the model to read it; absent when there is none.
/// </param>
public sealed record StrengthData(
    string Shell,
    int? ExitCode,
    bool TimedOut,
    bool OutputLimit,
    long OutputBytes,
    string OutputSha256,
    string Tail,
    StrengthSummary Strength,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Skill = null)
{
    /// <summary>The most characters of the report's end the result shows when the tests did not pass in the copy.</summary>
    public const int ShownOutput = 8_000;

    /// <summary>Whether <paramref name="data"/> is a strength check's result.</summary>
    public static bool Has(JsonElement data) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty("strength", out _);

    /// <summary>The figure, the verdict and every change the tests did not notice, in words, as the model reads them.</summary>
    public string Render()
    {
        StrengthSummary measured = Strength;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"strength: caught {measured.Caught} of {measured.Changes} changes");
        text.Append(measured.Changes > 0 ? string.Create(CultureInfo.InvariantCulture, $" ({measured.Caught / (double)measured.Changes:0.00})") : string.Empty);
        text.Append(ExitCode == 0 ? "; passed" : "; failed").Append(" (the bar: at least 0.90 of at least 20 changes, or of every site when there are fewer)\n");
        text.Append(CultureInfo.InvariantCulture, $"drawn from {measured.Sites} sites in {measured.Files} JavaScript source files");
        text.Append(measured.GoalFiles > 0 ? string.Create(CultureInfo.InvariantCulture, $", only the {measured.GoalFiles} this goal wrote") : string.Empty);
        text.Append("; seed ").Append(measured.Seed).Append('\n');
        if (measured.UnchangedMs is { } unchanged)
        {
            text.Append(CultureInfo.InvariantCulture, $"the tests passed in the unchanged copy in {unchanged / 1000.0:0.0} s\n");
        }

        if (measured.Problem is { } problem)
        {
            text.Append(problem).Append('\n');
        }

        if (measured.Survivors.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"not noticed ({measured.Survivors.Count}): each change below was made alone in a copy of the project, and the tests still passed. ");
            text.Append("For each, add or strengthen a test that fails with it; where a change cannot alter what the code does, make the code plainer so it can. Any edit of the sources or tests draws a new set of changes.");
            if (ExitCode != 0 && Skill is { } skill)
            {
                text.Append(CultureInfo.InvariantCulture, $" The skill {skill} shows how to write a test for each kind of change, with a worked example: read skill:{skill} before you change the tests.");
            }

            text.Append('\n');
            foreach (StrengthChangeData survivor in measured.Survivors)
            {
                text.Append(CultureInfo.InvariantCulture, $"{survivor.Path}:{survivor.Line}\n  before: {survivor.Before}\n  after:  {survivor.After}\n");
            }
        }

        if (measured.Problem is not null && measured.UnchangedMs is null && Tail.Length > 0)
        {
            text.Append("the end of the report, with the test output:\n").Append(Tail.Length <= ShownOutput ? Tail : "…" + Tail[^ShownOutput..]);
        }

        return text.ToString();
    }
}
