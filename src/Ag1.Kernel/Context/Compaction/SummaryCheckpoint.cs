using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context.Compaction;

/// <summary>
/// The checkpoint the harness builds from the journal's records when no summary was accepted (C9; audit of 2026-12-02, G13): the
/// objective; where the work stands, from the focus; the next steps, from the focus's next action and the open todo items; the active
/// task-state entries as the decisions and findings; every open item by id; and the evidence. What the summary before it kept is
/// carried over where the session's own records say nothing (live run of 2026-12-04: a checkpoint built without it lost the one fact
/// the conversation had kept only there, and the model made up another).
/// </summary>
internal static class SummaryCheckpoint
{
    /// <summary>The checkpoint of <paramref name="record"/>'s session, naming every id of <paramref name="required"/>, as <c>submit_summary</c>'s arguments.</summary>
    public static JsonElement Build(SessionRecord record, IReadOnlyList<string> required, JsonElement? previous = null)
    {
        TaskFocusSet focus = record.Cognition.Focus;
        string objective = record.ActiveGoal?.Started.Objective ?? focus.Objective ?? Text(previous, "objective") ?? "the conversation so far";
        string[] state = [.. new[] { ("phase", focus.Phase), ("subgoal", focus.Subgoal), ("goal phase", record.ActiveGoal is { } active ? CognitionJson.Word(active.Phase) : null) }
            .Where(static part => part.Item2 is not null).Select(static part => part.Item1 + ": " + part.Item2)];
        string? before = Text(previous, "currentState");
        string[] next = [.. (focus.NextAction is { } action ? new[] { action } : [])
            .Concat(record.Cognition.Todos.Where(static item => item.Status is TodoStatus.Open or TodoStatus.InProgress)
                .Select(static item => $"{TodoNumbers.Short(item)} [{CognitionJson.Word(item.Status)}] {item.Text}"))
            .Select(static step => Cut(step, 400)).Take(20)];
        string[] findings = [.. record.Cognition.Entries.Where(static entry => entry.Status == TaskEntryStatus.Active)
            .Select(static entry => Cut($"{TypedId.Format(entry.Id)} [{CognitionJson.Word(entry.Kind)}] {entry.Statement}", 600))];
        string[] evidence = [.. record.Shelf.ActiveLeases.Select(static lease => TypedId.Format(lease.ArtifactId))
            .Concat(record.Receipts.Where(receipt => record.ActiveGoal is { } goal && receipt.GoalId == goal.Id).Select(static receipt => TypedId.Format(receipt.ReceiptId)))
            .Distinct(StringComparer.Ordinal).Take(200)];
        return CognitionJson.Build(writer =>
        {
            writer.WriteString("objective", Cut(objective, 2_000));
            writer.WriteString("currentState", Cut(state.Length > 0 ? string.Join("; ", state) : before is not null ? "as the summary before this one had it: " + before : "as the open items and the decisions below record it", 2_000));
            Array(writer, "nextSteps", next.Length > 0 ? next : Strings(previous, "nextSteps").Select(static step => Cut(step, 400)).Take(20));
            Array(writer, "failedApproaches", Strings(previous, "failedApproaches").Select(static failed => Cut(failed, 600)).Take(20));
            Array(writer, "decisions", findings.Concat(Strings(previous, "decisions").Select(static decision => Cut(decision, 600))).Take(50));
            Array(writer, "openItems", required.Take(200));
            Array(writer, "fileRefs", []);
            Array(writer, "evidenceRefs", evidence);
        });
    }

    /// <summary>
    /// The arguments of the summary the session's last compaction activated, the model's or a checkpoint; null when no compaction
    /// was activated.
    /// </summary>
    public static async Task<JsonElement?> PreviousAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (record.Compaction is not { } compaction || record.Shelf.Artifact(compaction.Summary) is not { } artifact)
        {
            return null;
        }

        using JsonDocument summary = JsonDocument.Parse(await ReceiptStore.ReadAsync(blobs, artifact.Sha256, cancellationToken).ConfigureAwait(false));
        return summary.RootElement.Clone();
    }

    /// <summary><paramref name="text"/> cut to at most <paramref name="units"/> UTF-16 units, never inside a surrogate pair.</summary>
    private static string Cut(string text, int units) =>
        text.Length <= units ? text : text[..(char.IsHighSurrogate(text[units - 1]) ? units - 1 : units)];

    private static string? Text(JsonElement? summary, string name) =>
        summary is { } found && found.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static IEnumerable<string> Strings(JsonElement? summary, string name) =>
        summary is { } found ? SummaryChecks.Strings(found, name).Where(static item => item.Length > 0) : [];

    /// <summary>Writes <paramref name="items"/> as the array <paramref name="name"/>.</summary>
    public static void Array(Utf8JsonWriter writer, string name, IEnumerable<string> items)
    {
        writer.WriteStartArray(name);
        foreach (string item in items)
        {
            writer.WriteStringValue(item);
        }

        writer.WriteEndArray();
    }
}
