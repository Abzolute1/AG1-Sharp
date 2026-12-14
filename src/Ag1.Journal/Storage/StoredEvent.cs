using Ag1.Domain.Ids;
using Ag1.Domain.Journaling;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Storage;

/// <summary>
/// An event row exactly as stored: text and bytes, nothing parsed. Verification works on this form so that a
/// damaged row is reported as damage rather than failing to load.
/// </summary>
internal sealed record StoredEvent(
    long Seq,
    string Id,
    int Epoch,
    string Stream,
    long StreamSeq,
    string Type,
    int SchemaVersion,
    string OccurredUtc,
    string? CausationId,
    string? CorrelationId,
    byte[] Payload,
    byte[] PayloadSha256,
    byte[] PrevHash,
    byte[] Hash)
{
    /// <summary>The hash this row should carry, computed from its own columns.</summary>
    public Sha256Digest ComputeHash() => EventChain.ComputeHash(
        new Sha256Digest(PrevHash),
        new ChainedEvent(
            new Seq(Seq),
            new Epoch(Epoch),
            StreamId.Parse(Stream),
            StreamSeq,
            Type,
            SchemaVersion,
            OccurredUtc,
            new Sha256Digest(PayloadSha256)));

    /// <summary>Parses the row into the public event shape.</summary>
    public JournalEvent ToJournalEvent() => new(
        new Seq(Seq),
        EventId.Parse(Id),
        new Epoch(Epoch),
        StreamId.Parse(Stream),
        StreamSeq,
        Type,
        SchemaVersion,
        UtcTimestamp.Parse(OccurredUtc),
        Payload,
        new Sha256Digest(PayloadSha256),
        new Sha256Digest(PrevHash),
        new Sha256Digest(Hash))
    {
        CausationId = CausationId is null ? null : EventId.Parse(CausationId),
        CorrelationId = CorrelationId,
    };
}
