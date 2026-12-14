using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Goals;

/// <summary>
/// What the owner is shown of a rigorous check that did not pass (2026-12-10): for a strength check, the changes the tests did not notice,
/// from its receipt; for a review, its reason and each finding that stood, from the verdict its receipt's output keeps. Both the owner's
/// question (<see cref="GoalReviews"/>) and the desktop's <c>review.read</c> show it under the verifier's line, cut to about
/// <see cref="MostUnits"/> UTF-16 units. Words only; nothing decides on them.
/// </summary>
public static class RigorousFindings
{
    /// <summary>The most of the findings shown under one verifier, in UTF-16 units.</summary>
    public const int MostUnits = 3_000;

    /// <summary>
    /// The lines shown under <paramref name="receipt"/>'s verifier, each starting with two spaces; empty when it passed or is not a rigorous
    /// kind. <paramref name="verdict"/> is the review's stored verdict, or null when it could not be read.
    /// </summary>
    public static string Of(VerificationRecorded receipt, ReadOnlySpan<byte> verdict)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.Status == VerificationStatus.Passed)
        {
            return string.Empty;
        }

        var lines = new StringBuilder();
        if (receipt.Strength is { } strength)
        {
            lines.Append(CultureInfo.InvariantCulture, $"  the tests caught {strength.Caught} of {strength.Changes} changes; not noticed:");
            foreach (StrengthSurvivor survivor in strength.Survivors)
            {
                lines.Append(CultureInfo.InvariantCulture, $"\n  {survivor.Path}:{survivor.Line}: {survivor.Before.Trim()}  ->  {survivor.After.Trim()}");
            }
        }
        else if (receipt.Review is { } review)
        {
            lines.Append(CultureInfo.InvariantCulture, $"  {review.Reason ?? "it did not pass"}");
            Findings(lines, verdict);
        }

        return lines.Length <= MostUnits ? lines.ToString() : lines.ToString(0, MostUnits - 3) + "...";
    }

    private static void Findings(StringBuilder lines, ReadOnlySpan<byte> verdict)
    {
        if (verdict.IsEmpty)
        {
            return;
        }

        try
        {
            var reader = new Utf8JsonReader(verdict);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            if (!document.RootElement.TryGetProperty("findings", out JsonElement findings) || findings.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            int number = 0;
            foreach (JsonElement finding in findings.EnumerateArray())
            {
                number++;
                lines.Append(CultureInfo.InvariantCulture, $"\n  {number}. {Text(finding, "requirement")} ({Text(finding, "requirementAt")})");
                lines.Append(CultureInfo.InvariantCulture, $"\n     found: {Text(finding, "evidence")} ({Text(finding, "evidenceAt")})");
                if (Text(finding, "difference") is { Length: > 0 } difference)
                {
                    lines.Append(CultureInfo.InvariantCulture, $"\n     differs: {difference}");
                }
            }
        }
        catch (JsonException)
        {
            lines.Append("\n  (the stored verdict could not be read)");
        }
    }

    private static string Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? (value.GetString() ?? string.Empty).ReplaceLineEndings(" ") : string.Empty;
}
