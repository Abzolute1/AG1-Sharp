using System.Text.Json;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// Which lines of which files a goal has read (2026-12-10, plan-first slices 1 and 2), from the receipts of its own <c>read</c>
/// operations: each says the file, the digest of the whole file and the lines it returned. Receipts are blobs and a goal's operations
/// stay in the session's record, so what was read is known whatever the context archived. Lines are counted per path and per digest:
/// a file that changed since is a file not yet read.
/// </summary>
internal sealed class ReadCoverage
{
    private const string ReadKind = "read";

    private readonly Dictionary<Sha256Digest, ReadSpan?> _known = [];

    /// <summary>
    /// Whether the <c>read</c> operation <paramref name="read"/> returned a line that no earlier <c>read</c> of the goal had returned,
    /// of the same file at the same digest. False for anything that is not a succeeded read with line numbers, or outside a goal.
    /// </summary>
    public async Task<bool> TaughtAsync(SessionRecord record, IBlobStore blobs, OperationRecord read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(read);
        if (record.ActiveGoal is not { } goal || await SpanAsync(blobs, read, cancellationToken).ConfigureAwait(false) is not { } span)
        {
            return false;
        }

        var earlier = new List<(int First, int Last)>();
        foreach (OperationId id in goal.Operations)
        {
            if (id == read.Id)
            {
                break;
            }

            if (record.FindOperation(id) is { } operation
                && await SpanAsync(blobs, operation, cancellationToken).ConfigureAwait(false) is { } before
                && before.Same(span))
            {
                earlier.Add((before.First, before.Last));
            }
        }

        return Missing(Merge(earlier), span.First, span.Last).Count > 0;
    }

    /// <summary>
    /// The lines of <paramref name="path"/> the goal has read at its digest <paramref name="sha256"/>, merged and in order, and the
    /// file's line count as its latest such receipt gave it (0 when none did).
    /// </summary>
    public async Task<(IReadOnlyList<(int First, int Last)> Read, int TotalLines)> ReadAsync(SessionRecord record, IBlobStore blobs, string path, string sha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var ranges = new List<(int First, int Last)>();
        int total = 0;
        if (record.ActiveGoal is not { } goal)
        {
            return (ranges, total);
        }

        foreach (OperationId id in goal.Operations)
        {
            if (record.FindOperation(id) is { } operation
                && await SpanAsync(blobs, operation, cancellationToken).ConfigureAwait(false) is { } span
                && string.Equals(span.Path, path, StringComparison.Ordinal)
                && string.Equals(span.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                ranges.Add((span.First, span.Last));
                total = span.TotalLines;
            }
        }

        return (Merge(ranges), total);
    }

    /// <summary>
    /// The text of each line of <paramref name="path"/> at <paramref name="sha256"/> that the goal's reads returned, by its number: what a
    /// plan's step may be checked against without reading the file again.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, string>> LinesAsync(SessionRecord record, IBlobStore blobs, string path, string sha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var lines = new Dictionary<int, string>();
        if (record.ActiveGoal is not { } goal)
        {
            return lines;
        }

        foreach (OperationId id in goal.Operations)
        {
            if (record.FindOperation(id) is { } operation
                && await SpanAsync(blobs, operation, cancellationToken).ConfigureAwait(false) is { } span
                && string.Equals(span.Path, path, StringComparison.Ordinal)
                && string.Equals(span.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                foreach (string line in span.Text.Split('\n'))
                {
                    int tab = line.IndexOf('\t', StringComparison.Ordinal);
                    if (tab > 0 && int.TryParse(line.AsSpan(0, tab), System.Globalization.NumberStyles.AllowLeadingWhite, System.Globalization.CultureInfo.InvariantCulture, out int number))
                    {
                        lines[number] = line[(tab + 1)..];
                    }
                }
            }
        }

        return lines;
    }

    /// <summary>The ranges of 1 to <paramref name="last"/> from <paramref name="first"/> that <paramref name="merged"/> does not cover.</summary>
    public static IReadOnlyList<(int First, int Last)> Missing(IReadOnlyList<(int First, int Last)> merged, int first, int last)
    {
        var missing = new List<(int First, int Last)>();
        int next = first;
        foreach ((int from, int to) in merged)
        {
            if (to < next)
            {
                continue;
            }

            if (from > last)
            {
                break;
            }

            if (from > next)
            {
                missing.Add((next, Math.Min(last, from - 1)));
            }

            next = Math.Max(next, to + 1);
        }

        if (next <= last)
        {
            missing.Add((next, last));
        }

        return missing;
    }

    /// <summary>The ranges in order, each overlapping or adjoining pair made one.</summary>
    public static IReadOnlyList<(int First, int Last)> Merge(IEnumerable<(int First, int Last)> ranges)
    {
        var merged = new List<(int First, int Last)>();
        foreach ((int first, int last) in ranges.OrderBy(static range => range.First))
        {
            if (merged.Count > 0 && first <= merged[^1].Last + 1)
            {
                merged[^1] = (merged[^1].First, Math.Max(merged[^1].Last, last));
            }
            else
            {
                merged.Add((first, last));
            }
        }

        return merged;
    }

    /// <summary>The lines a succeeded <c>read</c> returned; null for any other operation or a receipt without line numbers.</summary>
    private async Task<ReadSpan?> SpanAsync(IBlobStore blobs, OperationRecord operation, CancellationToken cancellationToken)
    {
        if (operation is not { State: OperationState.Succeeded, ResultDigest: { } digest } || !string.Equals(operation.Kind, ReadKind, StringComparison.Ordinal))
        {
            return null;
        }

        if (!_known.TryGetValue(digest, out ReadSpan? span))
        {
            span = await LoadAsync(blobs, digest, cancellationToken).ConfigureAwait(false);
            _known[digest] = span;
        }

        return span;
    }

    private static async Task<ReadSpan?> LoadAsync(IBlobStore blobs, Sha256Digest digest, CancellationToken cancellationToken)
    {
        try
        {
            JsonElement data = (await ReceiptStore.LoadAsync(blobs, digest, cancellationToken).ConfigureAwait(false)).Data;
            return data.ValueKind == JsonValueKind.Object
                && Text(data, "path") is { } path
                && Text(data, "sha256") is { } sha256
                && Number(data, "firstLine") is { } first and > 0
                && Number(data, "lineCount") is { } count and > 0
                ? new ReadSpan(path, sha256, first, first + count - 1, Number(data, "totalLines") ?? 0, Text(data, "text") ?? string.Empty)
                : null;
        }
        catch (Exception failed) when (failed is JsonException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    /// <summary>The lines one read returned.</summary>
    private sealed record ReadSpan(string Path, string Sha256, int First, int Last, int TotalLines, string Text)
    {
        public bool Same(ReadSpan other) =>
            string.Equals(Path, other.Path, StringComparison.Ordinal) && string.Equals(Sha256, other.Sha256, StringComparison.OrdinalIgnoreCase);
    }
}
