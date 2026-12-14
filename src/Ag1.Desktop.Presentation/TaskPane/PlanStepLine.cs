using System.Globalization;
using System.Text.RegularExpressions;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One step of a plan as the Plans tab draws it (2026-12-11): its name and text first, what it produces, what it is after and its check
/// quieter under it, and where it stands on a line of its own: cancelled with why, or how its check last ran. A step of a plan of the
/// older form is its text, numbered here.
/// </summary>
/// <param name="Head">The step's name and text, <c>S1: …</c>, or its number and text for a plan of the older form.</param>
/// <param name="Details">What it produces, is after and checks, one a line; empty when it names none.</param>
/// <param name="Status">"Cancelled: why", "Check passed" or "Check failed"; empty when nothing is known.</param>
/// <param name="IsCancelled">Whether a revision cancelled it.</param>
public sealed partial record PlanStepLine(string Head, string Details, string Status, bool IsCancelled)
{
    private const string CancelledLine = "cancelled: ";

    /// <summary>Whether it has details.</summary>
    public bool HasDetails => Details.Length > 0;

    /// <summary>Whether its state is known.</summary>
    public bool HasStatus => Status.Length > 0;

    /// <summary>What a screen reader says for the step.</summary>
    public string AccessibleName => HasStatus ? Head.TrimEnd('.') + ". " + Status : Head;

    /// <summary>The lines of <paramref name="steps"/> as the Host's <c>plan.read</c> gives them, with the checks it reports.</summary>
    public static IReadOnlyList<PlanStepLine> Of(IReadOnlyList<string>? steps, IReadOnlyList<string>? checks)
    {
        var passed = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string check in checks ?? [])
        {
            int colon = check.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0)
            {
                passed[check[..colon]] = string.Equals(check[(colon + 2)..], "passed", StringComparison.Ordinal);
            }
        }

        var lines = new List<PlanStepLine>();
        foreach (string step in steps ?? [])
        {
            if (Named().Match(step) is not { Success: true } name)
            {
                lines.Add(new PlanStepLine(string.Create(CultureInfo.CurrentCulture, $"{lines.Count + 1}. {step}"), string.Empty, string.Empty, false));
                continue;
            }

            string[] parts = step.Split('\n');
            string? cancelled = parts.Skip(1).FirstOrDefault(static line => line.StartsWith(CancelledLine, StringComparison.Ordinal));
            string details = string.Join('\n', parts.Skip(1).Where(line => !ReferenceEquals(line, cancelled)));
            string status = cancelled is not null
                ? cancelled.Length > CancelledLine.Length ? "Cancelled: " + cancelled[CancelledLine.Length..] : "Cancelled"
                : passed.TryGetValue(name.Groups["id"].Value, out bool ran) ? ran ? "Check passed" : "Check failed" : string.Empty;
            lines.Add(new PlanStepLine(parts[0], details, status, cancelled is not null));
        }

        return lines;
    }

    /// <summary>A step that names itself, as a plan drafted in the journal gives it: <c>S1: …</c>.</summary>
    [GeneratedRegex(@"^(?<id>S[0-9]+): ", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex Named();
}
