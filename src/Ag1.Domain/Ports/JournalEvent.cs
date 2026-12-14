using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>An event as stored: the caller's part plus everything the writer assigned.</summary>
/// <param name="Seq">The global sequence number.</param>
/// <param name="Id">The event's unique identifier.</param>
/// <param name="Epoch">The writer epoch that appended it.</param>
/// <param name="Stream">The stream it belongs to.</param>
/// <param name="StreamSeq">Its position within the stream, starting at 1.</param>
/// <param name="Type">The event type name.</param>
/// <param name="SchemaVersion">The payload schema version.</param>
/// <param name="OccurredUtc">When the writer accepted it.</param>
/// <param name="Payload">The canonical payload bytes.</param>
/// <param name="PayloadSha256">The digest of <paramref name="Payload"/>.</param>
/// <param name="PrevHash">The hash of the previous event.</param>
/// <param name="Hash">This event's link in the hash chain.</param>
public sealed record JournalEvent(
    Seq Seq,
    EventId Id,
    Epoch Epoch,
    StreamId Stream,
    long StreamSeq,
    string Type,
    int SchemaVersion,
    DateTimeOffset OccurredUtc,
    ReadOnlyMemory<byte> Payload,
    Sha256Digest PayloadSha256,
    Sha256Digest PrevHash,
    Sha256Digest Hash)
{
    /// <summary>The event that caused this one, when there is one.</summary>
    public EventId? CausationId { get; init; }

    /// <summary>A free-form correlation key, when there is one.</summary>
    public string? CorrelationId { get; init; }
}
