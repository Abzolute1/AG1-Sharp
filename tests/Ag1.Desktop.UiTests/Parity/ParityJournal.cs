using System.Text;
using System.Text.Json.Nodes;
using Ag1.Contracts.Events;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Desktop.UiTests.Parity;

/// <summary>
/// A journal as AC-6.04 compares it (plan revision 96, design notes C40; plan revision 98, C42): each event's type
/// and payload digest, in order. The payloads of the events that carry what Windows assigns are compared with those fields left out,
/// and only those: the workspace folder's file id, a container's process id and its peak job memory, and the file identities the
/// repetition guard reads (its target revisions, and the result of each <c>guard.identity</c> read).
/// </summary>
internal sealed class ParityJournal
{
    /// <summary>The fields Windows assigns, by the event type that carries them: the owner's decision of 2026-11-24 (row D-P6-25).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> WindowsFacts = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [EventTypes.WorkspaceGranted] = ["fileId"],
        [EventTypes.ContainmentLaunched] = ["pid"],
        [EventTypes.ContainmentExited] = ["pid", "peakJobMemoryBytes"],
        [EventTypes.GuardObserved] = ["targetRevision"],
        [EventTypes.GuardBlocked] = ["targetRevision"],
        [EventTypes.GuardCleared] = ["targetRevision"],
    };

    /// <summary>The kind of the operation that reads a file's identity for the guard (R10), whose result is a fact Windows assigns (row D-P6-29).</summary>
    public const string IdentityKind = "guard.identity";

    /// <summary>What is left out of the outcome of an identity read: its result's digest, and nothing else (row D-P6-29).</summary>
    private static readonly string[] IdentityFacts = ["resultDigest"];

    private readonly IReadOnlyList<(string Type, Sha256Digest Digest, string Payload)> _events;

    private ParityJournal(IReadOnlyList<(string Type, Sha256Digest Digest, string Payload)> events) => _events = events;

    /// <summary>How many events it holds.</summary>
    public int Count => _events.Count;

    /// <summary>The types of its events, in order.</summary>
    public IEnumerable<string> Types => _events.Select(static one => one.Type);

    /// <summary>Reads every event of the journal in <paramref name="directory"/>.</summary>
    public static async Task<ParityJournal> ReadAsync(string directory, CancellationToken cancellationToken)
    {
        var events = new List<(string, Sha256Digest, string)>();
        await using JournalReader reader = SqliteJournal.OpenReader(directory);
        long next = 1;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadAsync(new Seq(next), JournalReader.MaxPageSize, cancellationToken);
            events.AddRange(page.Select(static one => (one.Type, one.PayloadSha256, Encoding.UTF8.GetString(one.Payload.Span))));
            if (page.Count < JournalReader.MaxPageSize)
            {
                return new ParityJournal(events);
            }

            next = page[^1].Seq.Value + 1;
        }
    }

    /// <summary>A journal of <paramref name="events"/>, for the comparison's own test.</summary>
    public static ParityJournal Of(IEnumerable<(string Type, string Payload)> events) =>
        new([.. events.Select(static one => (one.Type, Sha256Digest.Compute(Encoding.UTF8.GetBytes(one.Payload)), one.Payload))]);

    /// <summary>The ids of the verification receipts it holds, in order: what S1's completion cites (C42).</summary>
    public IReadOnlyList<string> ReceiptIds() =>
        [.. _events.Where(static one => string.Equals(one.Type, EventTypes.VerifyRecorded, StringComparison.Ordinal)).Select(static one => Text(one.Payload, "receiptId")!)];

    /// <summary>Where <paramref name="other"/> differs from this journal, each place said with both payloads; empty when the two are equal.</summary>
    public IReadOnlyList<string> DifferencesFrom(ParityJournal other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var found = new List<string>();
        if (Count != other.Count)
        {
            found.Add($"the CLI's journal holds {Count} events and the desktop's {other.Count}");
        }

        var identityReads = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < Math.Min(Count, other.Count); index++)
        {
            (string type, Sha256Digest digest, string payload) = _events[index];
            (string otherType, Sha256Digest otherDigest, string otherPayload) = other._events[index];
            if (string.Equals(type, EventTypes.OpProposed, StringComparison.Ordinal) && Text(payload, "kind") is IdentityKind && Text(payload, "operationId") is { } read)
            {
                _ = identityReads.Add(read);
            }

            string[]? facts = WindowsFacts.GetValueOrDefault(type)
                ?? (type is EventTypes.OpSucceeded or EventTypes.OpFailed && Text(payload, "operationId") is { } outcome && identityReads.Contains(outcome) ? IdentityFacts : null);
            if (!string.Equals(type, otherType, StringComparison.Ordinal))
            {
                found.Add($"event {index + 1}: {type} in the CLI's journal, {otherType} in the desktop's");
            }
            else if (facts is not null
                ? !string.Equals(Without(payload, facts), Without(otherPayload, facts), StringComparison.Ordinal)
                : digest != otherDigest)
            {
                found.Add($"event {index + 1}, {type}:\n  CLI:     {payload}\n  desktop: {otherPayload}");
            }
        }

        return found;
    }

    /// <summary>A text member of a payload; null when it has none.</summary>
    private static string? Text(string payload, string member) =>
        JsonNode.Parse(payload) is JsonObject parsed && parsed[member] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>The payload with <paramref name="fields"/> removed, written again in the order it had.</summary>
    private static string Without(string payload, string[] fields)
    {
        JsonObject parsed = JsonNode.Parse(payload)!.AsObject();
        foreach (string field in fields)
        {
            _ = parsed.Remove(field);
        }

        return parsed.ToJsonString();
    }
}
