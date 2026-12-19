using System.Globalization;
using System.Text;

namespace Ag1.Gate.Steps;

/// <summary>
/// G12, the Product Acceptance Exam (design spec §11, P8.7; plan revision 125, design notes H4): each id
/// of <see cref="Exam.Items"/> with evidence runs its test classes, and the exam report is written to the gate's folder, one table
/// per section with the id, its result and its evidence or gap. The step passes only when every id passes: a gap is a failure.
/// </summary>
internal sealed class ExamStep : GateStep
{
    /// <summary>The report's name in the gate's folder; the exam report is copied from it for the exit report.</summary>
    public const string ReportFile = "exam-report.md";

    public override string Id => "G12";

    public override string Title => "product acceptance exam";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var results = new List<(ExamItem Item, bool Passed, string Detail)>();
        foreach (ExamItem item in Exam.Items)
        {
            if (item.Gap is not null || item.Evidence.Count == 0)
            {
                // The gap says itself whether the id is not built or blocked.
                results.Add((item, false, item.Gap ?? "No evidence assigned."));
                continue;
            }

            var details = new List<string>();
            bool passed = true;
            foreach (IGrouping<string, (string Project, string Class)> project in item.Evidence.GroupBy(static evidence => evidence.Project, StringComparer.Ordinal))
            {
                if (string.Equals(project.Key, ExamItem.GateStep, StringComparison.Ordinal))
                {
                    // A step of this run, which passed before the exam: never run again, never assumed.
                    foreach ((_, string step) in project)
                    {
                        StepOutcome? outcome = context.Outcomes.LastOrDefault(outcome => string.Equals(outcome.Id, step, StringComparison.Ordinal));
                        passed &= outcome is { Passed: true };
                        details.Add(outcome is null ? $"{step}: did not run" : $"{step}: {(outcome.Passed ? "passed" : "failed")}");
                    }

                    continue;
                }

                string[] filter = [.. project.SelectMany(static evidence => (string[])["--filter-class", evidence.Class])];
                var tests = new TestStep("G12", project.Key, "exam-" + item.Id.ToLowerInvariant() + "-" + project.Key, coverage: false, filter);
                StepVerdict verdict = await tests.RunAsync(context, cancellationToken).ConfigureAwait(false);
                passed &= verdict.Passed;
                details.Add(project.Key + ": " + verdict.Detail);
            }

            results.Add((item, passed, string.Join("; ", details)));
        }

        await File.WriteAllTextAsync(Path.Combine(context.GateDirectory, ReportFile), Report(results), cancellationToken).ConfigureAwait(false);
        int count = results.Count(static result => result.Passed);
        string summary = string.Create(CultureInfo.InvariantCulture, $"{count} of {results.Count} exam ids pass; report at {ReportFile}");
        return count == results.Count ? StepVerdict.Pass(summary) : StepVerdict.Fail(summary + "; failing: " + string.Join(", ", results.Where(static result => !result.Passed).Select(static result => result.Item.Id)));
    }

    /// <summary>The exam report: one table per section (§11's "Exam report").</summary>
    internal static string Report(IReadOnlyList<(ExamItem Item, bool Passed, string Detail)> results)
    {
        var text = new StringBuilder("# Product Acceptance Exam\n");
        foreach (IGrouping<string, (ExamItem Item, bool Passed, string Detail)> section in results.GroupBy(static result => result.Item.Section, StringComparer.Ordinal))
        {
            text.Append(CultureInfo.InvariantCulture, $"\n## Section {section.Key}\n\n| Id | Scenario | Result | Evidence |\n|---|---|---|---|\n");
            foreach ((ExamItem item, bool passed, string detail) in section)
            {
                text.Append(CultureInfo.InvariantCulture, $"| {item.Id} | {item.Scenario} | {(passed ? "PASS" : "FAIL")} | {detail.Replace("|", "\\|", StringComparison.Ordinal)} |\n");
            }
        }

        return text.ToString();
    }
}
