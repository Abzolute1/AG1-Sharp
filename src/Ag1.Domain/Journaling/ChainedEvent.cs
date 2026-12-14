using Ag1.Domain.Primitives;

namespace Ag1.Domain.Journaling;

/// <summary>The fields of an event row that its hash covers (design spec §7.3.1).</summary>
/// <param name="Seq">The global sequence number.</param>
/// <param name="Epoch">The writer epoch that appended it.</param>
/// <param name="Stream">The stream it belongs to.</param>
/// <param name="StreamSeq">Its position within the stream, starting at 1.</param>
/// <param name="Type">The event type name.</param>
/// <param name="SchemaVersion">The payload schema version.</param>
/// <param name="OccurredUtc">The timestamp text exactly as stored.</param>
/// <param name="PayloadSha256">The digest of the canonical payload bytes.</param>
public readonly record struct ChainedEvent(
    Seq Seq,
    Epoch Epoch,
    StreamId Stream,
    long StreamSeq,
    string Type,
    int SchemaVersion,
    string OccurredUtc,
    Sha256Digest PayloadSha256);
