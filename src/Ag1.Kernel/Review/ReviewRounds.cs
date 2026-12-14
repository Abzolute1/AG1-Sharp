using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Review;

/// <summary>
/// What the earlier reviews of a goal leave the next one (2026-12-10), from their recorded verdicts and never from the conversation: the
/// findings that stood, to be confirmed fixed first, and the places already checked, by their requirement's place only, so that the next
/// review looks elsewhere. Newest review first, at most <see cref="MostBytes"/> bytes of UTF-8.
/// </summary>
internal static class ReviewRounds
{
    /// <summary>The most the earlier rounds take of the reviewer's opening message.</summary>
    public const int MostBytes = 6 * 1024;

    /// <summary>What the artifact of a review's verdict is called, on the <c>check</c> operation that ran it.</summary>
    public const string Selector = "review";

    /// <summary>The verdicts of the earlier reviews of <paramref name="goal"/>, newest first.</summary>
    public static IEnumerable<ArtifactRecorded> Verdicts(SessionRecord record, GoalRecord goal)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(goal);
        return record.Shelf.Newest.Where(artifact => string.Equals(artifact.Tool, KernelTools.Check, StringComparison.Ordinal)
            && string.Equals(artifact.Selector, Selector, StringComparison.Ordinal)
            && artifact.OperationId is { } operation && goal.Operations.Contains(operation));
    }

    /// <summary>The earlier rounds' part of the opening message; empty for a goal's first review.</summary>
    public static async Task<string> TextAsync(SessionRecord record, GoalRecord goal, IBlobStore blobs, CancellationToken cancellationToken)
    {
        var findings = new List<string>();
        var places = new List<string>();
        foreach (ArtifactRecorded verdict in Verdicts(record, goal))
        {
            using JsonDocument stored = JsonDocument.Parse(await ReceiptStore.ReadAsync(blobs, verdict.Sha256, cancellationToken).ConfigureAwait(false));
            findings.AddRange(stored.RootElement.GetProperty("findings").EnumerateArray().Select(static entry => Finding(VerdictEntry.Of(entry, finding: true))));
            places.AddRange(stored.RootElement.GetProperty("checked").EnumerateArray().Select(static entry => Place(VerdictEntry.Of(entry, finding: false))));
        }

        if (findings.Count == 0 && places.Count == 0)
        {
            return string.Empty;
        }

        var text = new StringBuilder("\nEarlier reviews of this goal.\n");
        int bytes = Encoding.UTF8.GetByteCount(text.ToString());
        Bounded(text, ref bytes, "These findings stood. Check each first: report again any that still stands.", findings);
        Bounded(text, ref bytes, "These places were already checked. After the findings above, look elsewhere.", places.Distinct(StringComparer.Ordinal));
        return text.ToString();
    }

    private static string Finding(VerdictEntry entry) =>
        $"- {entry.RequirementAt}: \"{entry.Requirement}\" - found {entry.EvidenceAt}{(entry.Command is { } command ? " (" + command + ")" : string.Empty)}: \"{entry.Evidence}\" - {entry.Difference}";

    private static string Place(VerdictEntry entry) =>
        ReviewPlace.Of(entry.RequirementAt).Kind == ReviewPlaceKind.Goal ? $"- goal: \"{entry.Requirement}\"" : "- " + entry.RequirementAt.Trim();

    private static void Bounded(StringBuilder text, ref int bytes, string heading, IEnumerable<string> lines)
    {
        bool headed = false;
        foreach (string line in lines)
        {
            string added = (headed ? string.Empty : heading + "\n") + line.ReplaceLineEndings(" ") + "\n";
            int size = Encoding.UTF8.GetByteCount(added);
            if (bytes + size > MostBytes)
            {
                return;
            }

            text.Append(added);
            bytes += size;
            headed = true;
        }
    }
}
