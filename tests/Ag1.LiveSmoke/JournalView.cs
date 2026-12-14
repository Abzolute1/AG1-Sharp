using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// The gate Host's journal as <c>journal.read</c> gives it to the owner, read whole after a scenario's turns, with the few questions
/// the extended verdicts ask of it. Payloads are camelCase JSON (<c>src/Ag1.Contracts/Events</c>); only the members named here are read.
/// </summary>
internal sealed class JournalView
{
    private const int Page = 1_024;

    private JournalView(IReadOnlyList<JournalEventBody> events) => Events = events;

    /// <summary>Every event, in order.</summary>
    public IReadOnlyList<JournalEventBody> Events { get; }

    /// <summary>Reads the whole journal through <paramref name="client"/>.</summary>
    public static async Task<JournalView> ReadAsync(GateClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var events = new List<JournalEventBody>();
        long from = 1;
        while (true)
        {
            JournalReadResultBody page = await client.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(from, Page), cancellationToken).ConfigureAwait(false);
            events.AddRange(page.Events);
            if (page.Events.Count == 0 || page.Events[^1].Seq >= page.Head)
            {
                return new JournalView(events);
            }

            from = page.Events[^1].Seq + 1;
        }
    }

    /// <summary>A view of <paramref name="events"/>, for tests.</summary>
    public static JournalView Of(IReadOnlyList<JournalEventBody> events) => new(events);

    /// <summary>The stream name of <paramref name="session"/>.</summary>
    public static string StreamOf(SessionId session) => "session/" + session;

    /// <summary>The events of <paramref name="stream"/> of type <paramref name="type"/>, in order.</summary>
    public IEnumerable<JournalEventBody> Of(string stream, string type) =>
        Events.Where(one => string.Equals(one.Stream, stream, StringComparison.Ordinal) && string.Equals(one.Type, type, StringComparison.Ordinal));

    /// <summary>The events of type <paramref name="type"/> in any stream, in order.</summary>
    public IEnumerable<JournalEventBody> All(string type) => Events.Where(one => string.Equals(one.Type, type, StringComparison.Ordinal));

    /// <summary>
    /// The tools a session's model called, in order: each <c>op.proposed</c>'s <c>kind</c>, without the operations the harness
    /// runs on its own (they have a dot in their kind, such as <c>write.preview</c> or <c>compaction.summary</c>).
    /// </summary>
    public IReadOnlyList<string> ToolsCalled(string stream) =>
        [.. Of(stream, "op.proposed").Select(static one => Text(one.Payload, "kind") ?? "?").Where(static kind => !kind.Contains('.', StringComparison.Ordinal))];

    /// <summary>The <c>artifact.recorded</c> events of a stream whose <c>tool</c> is <paramref name="tool"/>.</summary>
    public IReadOnlyList<JournalEventBody> Artifacts(string stream, string tool) =>
        [.. Of(stream, "artifact.recorded").Where(one => string.Equals(Text(one.Payload, "tool"), tool, StringComparison.Ordinal))];

    /// <summary>Every <c>context.reduced</c> entry of a stream as (sequence, rung, artifact id).</summary>
    public IReadOnlyList<(long Seq, string Rung, string? ArtifactId)> Reductions(string stream) =>
        [.. Of(stream, "context.reduced").SelectMany(static one => Array(one.Payload, "entries").Select(entry => (one.Seq, Text(entry, "rung") ?? "?", Text(entry, "artifactId"))))];

    /// <summary>A string member of a payload, or null.</summary>
    public static string? Text(JsonElement payload, string member) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(member, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A whole-number member of a payload, or null.</summary>
    public static long? Number(JsonElement payload, string member) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(member, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : null;

    /// <summary>An array member of a payload, or none.</summary>
    public static IEnumerable<JsonElement> Array(JsonElement payload, string member) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(member, out JsonElement value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
}
