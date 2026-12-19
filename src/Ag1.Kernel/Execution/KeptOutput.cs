using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// A command's output too long for its result (2026-12-11). In long run 6, 169 of 171 test runs piped their output through a filter
/// and 50 of 144 debugging runs repeated the run before unchanged only to see another part of its output: the result showed the
/// last 24 KiB, and nothing else of it could be read. Now the whole output of such a <c>shell</c> command is recorded as an artifact
/// in the batch of its outcome, and its result shows the artifact as a large result arriving is shown (<see cref="ShapedText"/>):
/// how many bytes and lines, its start, the lines that speak of failures, its end, and the one <c>artifact</c> call that reads any
/// part. A <c>check</c>, whose output is always recorded, is shown the same way when its output is longer than the end it keeps.
/// </summary>
/// <remarks>
/// <para>
/// The result is worded from the journal alone: the operation's receipt and the artifact recorded with its outcome, whose stored
/// bytes never change (CV-8). The same words come back on every rebuild of the history.
/// </para>
/// <para>
/// Lifetime and room: the bytes are those the tool host already sent and the Kernel already stored for every command (CO-5); keeping
/// them readable adds nothing on disk. Command output is bounded by <see cref="ToolOutputChunk.MaxCommandBytes"/>. The stored bytes live
/// as long as the session's journal. What the model may read back is the newest <see cref="SessionBytes"/> of kept output of the
/// session: an older one is dropped from <c>artifact</c>'s reach, and reading it says so in plain words.
/// </para>
/// </remarks>
internal static class KeptOutput
{
    /// <summary>The stream that is kept, and the selector of its artifact.</summary>
    public const string Selector = ToolStreams.Output;

    /// <summary>The tool whose long output is kept.</summary>
    public const string Shell = "shell";

    /// <summary>The tool whose output is kept with its exit.</summary>
    public const string Job = "job";

    /// <summary>Whether a result of <paramref name="entry"/> can show a kept output: <c>shell</c>, <c>check</c> and <c>job</c>.</summary>
    public static bool Shows(ToolCatalogEntry entry) => entry.Name is Shell or Job || string.Equals(entry.Name, KernelTools.Check, StringComparison.Ordinal);

    /// <summary>
    /// How much of a <c>shell</c> result's budget its header lines may take (<c>ShellSpec</c>): an output longer than the budget less
    /// this is kept. With the budget of 24 KiB, an output of more than 24,064 bytes.
    /// </summary>
    public const int HeaderReserveBytes = 512;

    /// <summary>How much of the end of a check's output its receipt keeps (<c>ToolLimits.ShellTailBytes</c>): a longer output is shown kept.</summary>
    public const long CheckTailBytes = 64 * 1024;

    /// <summary>
    /// How much of the end of a job's output a call shows unless it asks for more (<c>JobTool</c>): an output kept with the exit that is
    /// longer is shown kept (2026-12-11). The tool host keeps a job's whole output up to 8 MiB; a longer one, its last 64 KiB.
    /// </summary>
    public const long JobTailBytes = 8 * 1024;

    /// <summary>
    /// The most bytes of kept output one session can read back: 256 MiB, 32 commands at the current output limit or some 850 test
    /// runs of 300 KB. A search of every artifact reads them all, so it is this that bounds how long one search can take.
    /// </summary>
    public const long SessionBytes = 256L * 1024 * 1024;

    /// <summary>The artifact that keeps <paramref name="streams"/>' output of a <c>shell</c> call, when it is too long for the result.</summary>
    public static ArtifactRecorded? Record(OperationRequest request, OperationId operation, IReadOnlyDictionary<string, BlobReference> streams, IIdSource ids) =>
        string.Equals(request.Entry.Name, Shell, StringComparison.Ordinal) && streams.TryGetValue(Selector, out BlobReference output) && output.Size > Inline(request.Entry)
            ? new ArtifactRecorded(ArtifactId.New(ids), ArtifactKind.Output, output.Digest, output.Size, Shell, operation, Selector: Selector)
            : null;

    /// <summary>The output of <paramref name="operation"/> of the tool <paramref name="entry"/> that its result shows from its artifact; null when it shows it itself.</summary>
    /// <remarks>A job's artifact is its output only when it holds every byte the job wrote; one that holds its last 64 KiB is not shown so.</remarks>
    public static ArtifactRecorded? Of(SessionRecord record, ToolCatalogEntry entry, OperationId operation, ToolReceipt receipt)
    {
        long inline = Inline(entry);
        ArtifactRecorded? kept = inline == long.MaxValue
            ? null
            : record.Shelf.Newest.FirstOrDefault(artifact => artifact.Kind == ArtifactKind.Output && artifact.OperationId == operation
                && string.Equals(artifact.Selector, Selector, StringComparison.Ordinal) && artifact.Bytes > inline);
        return kept is not null && string.Equals(entry.Name, Job, StringComparison.Ordinal)
            && !(receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("outputBytes", out JsonElement written)
                && written.ValueKind == JsonValueKind.Number && written.GetInt64() == kept.Bytes)
            ? null
            : kept;
    }

    /// <summary>
    /// Whether the output of a <c>shell</c> call, too long for its result, could not be kept: the blob store refused it (a full disk), so
    /// no artifact holds it and its digest names no stored blob. The receipt's end is then all there is of it.
    /// </summary>
    public static async Task<bool> LostAsync(IBlobStore blobs, ToolCatalogEntry entry, ToolReceipt receipt, CancellationToken cancellationToken) =>
        string.Equals(entry.Name, Shell, StringComparison.Ordinal)
        && receipt.Streams.FirstOrDefault(static stream => string.Equals(stream.Name, Selector, StringComparison.Ordinal)) is { } output
        && output.Bytes > Inline(entry)
        && !await blobs.ExistsAsync(output.Sha256, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The receipt as its tool renders it for the model: marked <see cref="KeptOutputWords.Member"/>, with no tail, when
    /// <paramref name="kept"/> holds the output; marked false, its tail kept, when the output was <paramref name="lost"/>; with the mark
    /// taken away otherwise, since only the Kernel sets it.
    /// </summary>
    public static ToolReceipt Shown(ToolReceipt receipt, ArtifactRecorded? kept, bool lost = false)
    {
        if (receipt.Data.ValueKind != JsonValueKind.Object || receipt.Data.TryGetProperty("strength", out _)
            || !receipt.Data.TryGetProperty("tail", out JsonElement tail) || tail.ValueKind != JsonValueKind.String
            || (kept is null && !lost && !receipt.Data.TryGetProperty(KeptOutputWords.Member, out _)))
        {
            return receipt;
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in receipt.Data.EnumerateObject())
            {
                if (member.NameEquals(KeptOutputWords.Member) || (kept is not null && member.NameEquals("tail")))
                {
                    continue;
                }

                member.WriteTo(writer);
            }

            if (kept is not null)
            {
                writer.WriteString("tail", string.Empty);
                writer.WriteBoolean(KeptOutputWords.Member, true);
            }
            else if (lost)
            {
                writer.WriteBoolean(KeptOutputWords.Member, false);
            }

            writer.WriteEndObject();
        }

        using JsonDocument shown = JsonDocument.Parse(buffer.ToArray());
        return receipt with { Data = shown.RootElement.Clone() };
    }

    /// <summary>The most of <paramref name="entry"/>'s output its result shows itself; <see cref="long.MaxValue"/> for a tool whose output is never kept.</summary>
    private static long Inline(ToolCatalogEntry entry) => entry.Name switch
    {
        Shell => entry.ResultBudgetBytes - HeaderReserveBytes,
        KernelTools.Check => CheckTailBytes,
        Job => JobTailBytes,
        _ => long.MaxValue,
    };

    /// <summary>What follows the result's own lines: the kept output as a large result is shown, from the artifact's stored bytes.</summary>
    public static async Task<string> FormAsync(IBlobStore blobs, ArtifactRecorded kept, ToolReceipt receipt, CancellationToken cancellationToken)
    {
        // Read as a stream, never whole: an older kept output may be 64 MiB (2026-12-11, the Host's backpressure test).
        Stream content = await blobs.OpenReadAsync(kept.Sha256, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            bool truncated = receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("outputLimit", out JsonElement limit) && limit.ValueKind == JsonValueKind.True;
            var source = new StubSource(kept.ArtifactId.ToString(), kept.Tool, Text: null, kept.Bytes, Convert.ToHexStringLower(kept.Sha256.ToArray()), OutputTruncated: truncated);
            return await ShapedStream.ForAsync(source, content, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether a result's text already shows a kept output in the shape a large result takes, and is not shaped again when it arrives:
    /// its first <c>output:</c> line, which comes before anything the command printed, identifies the saved output or prefix.
    /// </summary>
    public static bool Shows(string text)
    {
        int start = text.StartsWith("output: ", StringComparison.Ordinal) ? 0 : text.IndexOf("\noutput: ", StringComparison.Ordinal);
        if (start < 0)
        {
            return false;
        }

        start += start == 0 && text[0] == 'o' ? 0 : 1;

        int end = text.IndexOf('\n', start);
        ReadOnlySpan<char> line = end < 0 ? text.AsSpan(start) : text.AsSpan(start, end - start);
        return line.EndsWith(KeptOutputWords.Ending, StringComparison.Ordinal) || line.EndsWith(KeptOutputWords.Truncated, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="artifact"/> is a kept output the session can no longer read back: newer kept outputs fill
    /// <see cref="SessionBytes"/> without it. Worked out from the shelf alone, so every rebuild agrees.
    /// </summary>
    public static bool Dropped(ArtifactShelf shelf, ArtifactRecorded artifact)
    {
        if (!IsKept(artifact))
        {
            return false;
        }

        long newer = 0;
        foreach (ArtifactRecorded one in shelf.Newest.Where(IsKept))
        {
            newer += one.Bytes;
            if (one.ArtifactId == artifact.ArtifactId)
            {
                return newer > SessionBytes;
            }
        }

        return false;
    }

    /// <summary>Every kept output of the session that was dropped, newest first.</summary>
    public static IEnumerable<ArtifactRecorded> DroppedOf(ArtifactShelf shelf)
    {
        long newer = 0;
        foreach (ArtifactRecorded one in shelf.Newest.Where(IsKept))
        {
            newer += one.Bytes;
            if (newer > SessionBytes)
            {
                yield return one;
            }
        }
    }

    /// <summary>The plain words <c>artifact</c> answers with for a kept output that was dropped.</summary>
    public static string DroppedWords(ArtifactRecorded artifact) => string.Create(
        CultureInfo.InvariantCulture,
        $"Artifact {artifact.ArtifactId} held the output of a {artifact.Tool} call, {artifact.Bytes} bytes. It was dropped to keep room: a session keeps the newest {SessionBytes / (1024 * 1024)} MiB of long command output readable. Run the command again if you need its output.");

    private static bool IsKept(ArtifactRecorded artifact) =>
        artifact.Kind == ArtifactKind.Output && string.Equals(artifact.Selector, Selector, StringComparison.Ordinal)
        && (artifact.Tool is Shell or Job || string.Equals(artifact.Tool, KernelTools.Check, StringComparison.Ordinal));
}
