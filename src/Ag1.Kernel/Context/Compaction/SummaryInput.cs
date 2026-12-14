using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context.Compaction;

/// <summary>
/// What a summary request is given (audit 2026-12-02, V14, X4): the projection the request it would shorten was compiled to, up to the cut,
/// with every archive a marker there names given after the marker, so that what was archived is summarised too; in one request when that
/// fits the window, else in parts of whole rounds, each summarised on its own and put together by the harness item by item.
/// </summary>
internal static partial class SummaryInput
{
    /// <summary>How many times a part whose request overflowed the provider is split before the compaction gives up (the reference's retry.rs).</summary>
    public const int MaxSplits = 3;

    /// <summary>
    /// The messages a summary of everything up to <paramref name="cut"/> covers, as <paramref name="compiled"/> projected them; null when the
    /// compile left no projection to read, and the caller takes the messages as the ledger has them.
    /// </summary>
    public static async Task<IReadOnlyList<ModelMessage>?> ReadAsync(CompiledContext compiled, long cut, SessionRecord record, IBlobStore blobs, IFormRenderer renderer, string boundary, CancellationToken cancellationToken)
    {
        if (compiled.Result is not { } result)
        {
            return null;
        }

        var archives = new Dictionary<ModelMessage, string>(ReferenceEqualityComparer.Instance);
        foreach (Marker marker in result.Markers.Where(static marker => marker.Kind is MarkerKind.Catalog or MarkerKind.Custody))
        {
            if (Markers.Range(marker.State) is not null)
            {
                archives[marker.Form.Message!] = marker.State[(marker.State.IndexOf(' ', StringComparison.Ordinal) + 1)..];
            }
        }

        var input = new List<ModelMessage>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int at = 0; at < result.Projection.Count && at < result.Positions.Count; at++)
        {
            if (result.Positions[at] > cut)
            {
                continue;
            }

            ModelMessage message = result.Projection[at];
            input.Add(message);
            if (archives.TryGetValue(message, out string? named))
            {
                await ExpandAsync(named, record, blobs, renderer, boundary, input, seen, cancellationToken).ConfigureAwait(false);
            }
        }

        return input;
    }

    /// <summary>
    /// The parts <paramref name="input"/> is asked in: one when all of it fits <paramref name="room"/> tokens, else runs of whole units — a user
    /// message, a tail with the answer after it, an answer with its results — each within the room. Null when a unit alone does not fit.
    /// </summary>
    public static List<List<ModelMessage>>? Parts(IReadOnlyList<ModelMessage> input, long room, Func<ModelMessage, long> tokens)
    {
        var parts = new List<List<ModelMessage>>();
        var part = new List<ModelMessage>();
        long used = 0;
        foreach (List<ModelMessage> unit in Units(input))
        {
            long cost = unit.Sum(tokens);
            if (cost > room)
            {
                return null;
            }

            if (used + cost > room && part.Count > 0)
            {
                parts.Add(part);
                (part, used) = ([], 0);
            }

            part.AddRange(unit);
            used += cost;
        }

        if (part.Count > 0)
        {
            parts.Add(part);
        }

        return parts;
    }

    /// <summary>A part split in two at a unit boundary near its middle, for a request the provider found too long (retry.rs); null for a part of one unit.</summary>
    public static (List<ModelMessage> First, List<ModelMessage> Second)? Split(List<ModelMessage> part)
    {
        List<List<ModelMessage>> units = [.. Units(part)];
        if (units.Count < 2)
        {
            return null;
        }

        int half = units.Count / 2;
        return ([.. units.Take(half).SelectMany(static unit => unit)], [.. units.Skip(half).SelectMany(static unit => unit)]);
    }

    /// <summary>
    /// The summaries of the parts put together by the harness, item by item, never by asking a model to summarise a summary: the objective,
    /// the state and the next steps of the latest part; every other list joined in order, each item once, the newest kept where a list is
    /// longer than <c>submit_summary</c> allows.
    /// </summary>
    public static JsonElement Combine(IReadOnlyList<JsonElement> parts) => CognitionJson.Build(writer =>
    {
        JsonElement latest = parts[^1];
        writer.WriteString("objective", latest.GetProperty("objective").GetString());
        writer.WriteString("currentState", latest.GetProperty("currentState").GetString());
        List("nextSteps", 20, [latest]);
        List("failedApproaches", 20, parts);
        List("decisions", 50, parts);
        List("openItems", 200, parts);
        List("fileRefs", 100, parts);
        List("evidenceRefs", 200, parts);

        void List(string name, int most, IEnumerable<JsonElement> from)
        {
            string[] items = [.. from.SelectMany(part => SummaryChecks.Strings(part, name)).Distinct(StringComparer.Ordinal)];
            writer.WriteStartArray(name);
            foreach (string item in items.Skip(Math.Max(0, items.Length - most)))
            {
                writer.WriteStringValue(item);
            }

            writer.WriteEndArray();
        }
    });

    /// <summary>
    /// The units of <paramref name="input"/> that are never parted: a user message; a tail with the answer it stood before and that answer's
    /// results; an answer with its results. A part of whole units keeps every call with its result on either wire.
    /// </summary>
    private static IEnumerable<List<ModelMessage>> Units(IReadOnlyList<ModelMessage> input)
    {
        var unit = new List<ModelMessage>();
        for (int at = 0; at < input.Count; at++)
        {
            bool starts = input[at] is UserMessage or TailMessage || (input[at] is AssistantMessage && (at == 0 || input[at - 1] is not TailMessage));
            if (starts && unit.Count > 0)
            {
                yield return unit;
                unit = [];
            }

            unit.Add(input[at]);
        }

        if (unit.Count > 0)
        {
            yield return unit;
        }
    }

    /// <summary>Adds what the archive <paramref name="id"/> holds, then what every archive it names holds, each once.</summary>
    private static async Task ExpandAsync(string id, SessionRecord record, IBlobStore blobs, IFormRenderer renderer, string boundary, List<ModelMessage> input, HashSet<string> seen, CancellationToken cancellationToken)
    {
        var queue = new Queue<string>([id]);
        while (queue.Count > 0)
        {
            string next = queue.Dequeue();
            if (!seen.Add(next) || !ArtifactId.TryParse(next, out ArtifactId artifactId) || record.Shelf.Artifact(artifactId) is not { } artifact || !Archive.Is(artifact))
            {
                continue;
            }

            string content = Encoding.UTF8.GetString(await Recorded.ArtifactContent.ReadAsync(blobs, artifact, cancellationToken).ConfigureAwait(false));
            input.Add(renderer.Archived(next, content, boundary));
            foreach (Match named in ArtifactIds().Matches(content))
            {
                queue.Enqueue(named.Value);
            }
        }
    }

    [GeneratedRegex("art_[0-9a-f]{32}", RegexOptions.CultureInvariant, 1_000)]
    private static partial Regex ArtifactIds();
}
