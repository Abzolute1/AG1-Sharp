using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Journaling;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Projection;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Writing;

/// <summary>
/// Appends one batch inside the caller's transaction: stream compare-and-swap, registry validation, projection
/// rules, then the event rows with their sequence numbers and chain hashes (design spec §7.3.2 step 3).
/// It tracks the head as it would be if the transaction commits; the caller confirms or discards that.
/// </summary>
internal sealed class EventAppender
{
    /// <summary>The most events one batch may carry.</summary>
    public const int MaxEventsPerBatch = 256;

    private const int MaxCorrelationLength = 128;

    private readonly JournalTables _tables;
    private readonly IAppendObserver? _observer;
    private long _committedSeq;
    private Sha256Digest _committedHash;
    private long _headSeq;
    private Sha256Digest _headHash;

    public EventAppender(JournalTables tables, IAppendObserver? observer = null)
    {
        _tables = tables;
        _observer = observer;
    }

    /// <summary>The epoch stamped on every event this appender writes.</summary>
    public Epoch Epoch { get; private set; }

    /// <summary>Adopts a head read from the database inside the current transaction.</summary>
    public void Reset(Seq headSeq, Sha256Digest headHash, Epoch epoch)
    {
        _headSeq = headSeq.Value;
        _headHash = headHash;
        Epoch = epoch;
    }

    /// <summary>The head as it stands now, to return to if one request is undone.</summary>
    public (long Seq, Sha256Digest Hash) Mark() => (_headSeq, _headHash);

    public void Restore((long Seq, Sha256Digest Hash) mark) => (_headSeq, _headHash) = mark;

    /// <summary>The transaction committed: the working head is now the real head.</summary>
    public void Confirm() => (_committedSeq, _committedHash) = (_headSeq, _headHash);

    /// <summary>The transaction was rolled back: forget everything appended in it.</summary>
    public void Discard() => (_headSeq, _headHash) = (_committedSeq, _committedHash);

    /// <summary>Writes the working head to <c>meta</c>, when the transaction appended anything.</summary>
    public void WriteHead()
    {
        if (_headSeq != _committedSeq)
        {
            _tables.Database.SetMeta(MetaKeys.HeadSeq, _headSeq.ToString(CultureInfo.InvariantCulture));
            _tables.Database.SetMeta(MetaKeys.HeadHash, _headHash.ToString());
        }
    }

    /// <summary>Appends <paramref name="events"/> to <paramref name="stream"/>.</summary>
    /// <param name="stream">The stream of the batch.</param>
    /// <param name="expected">The version the caller expects, or null to append without a check (recovery only).</param>
    /// <param name="events">The events, in order.</param>
    /// <param name="now">The timestamp stamped on every event of the batch.</param>
    public AppendReceipt Append(StreamId stream, StreamVersion? expected, IReadOnlyList<NewEvent> events, DateTimeOffset now)
    {
        if (events.Count is 0 or > MaxEventsPerBatch)
        {
            throw new JournalException(ErrorCodes.BatchInvalid, $"A batch carries 1 to {MaxEventsPerBatch} events.");
        }

        long version = _tables.Events.StreamVersion(stream);
        if (expected is { } expectedVersion && expectedVersion.Value != version)
        {
            throw new JournalException(
                ErrorCodes.ConcurrencyConflict,
                string.Create(CultureInfo.InvariantCulture, $"Stream {stream} is at version {version}, not {expectedVersion.Value}."));
        }

        var scope = new BatchScope { ExpectedVersion = expected?.Value };
        long firstSeq = _headSeq + 1;
        string occurred = UtcTimestamp.ToText(now);
        for (int index = 0; index < events.Count; index++)
        {
            NewEvent offered = events[index];
            EventPayload payload = Validate(offered, stream);
            var context = new EventContext(new Seq(_headSeq + 1), Epoch, now, stream, scope, version + 1, Replaying: false);
            _observer?.Applying(payload);
            if (stream.Kind != StreamKind.Journal && ProjectionRules.Apply(payload, context, _tables).ReplayOf is { } original)
            {
                return index == 0
                    ? new AppendReceipt(original, original, new StreamVersion(version)) { WasReplay = true }
                    : throw Reject.Precondition("An event that repeats a stored one must be the first of its batch.");
            }

            version++;
            Insert(offered, stream, version, occurred);
        }

        scope.RequireDischarged();
        return new AppendReceipt(new Seq(firstSeq), new Seq(_headSeq), new StreamVersion(version)) { OccurredUtc = now };
    }

    private static EventPayload Validate(NewEvent offered, StreamId stream)
    {
        EventPayload payload = EventRegistry.Decode(offered.Type, offered.SchemaVersion, offered.Payload.Span);
        if (!EventRegistry.DescriptorOf(payload).BelongsOn(stream.Kind))
        {
            throw new JournalException(ErrorCodes.BatchInvalid, $"'{offered.Type}' does not belong on stream {stream}.");
        }

        if (offered.CorrelationId is { } correlation
            && (correlation.Length is 0 or > MaxCorrelationLength || correlation.Any(char.IsControl)))
        {
            throw new JournalException(ErrorCodes.BatchInvalid, "A correlation id is 1 to 128 characters without control characters.");
        }

        return payload;
    }

    private void Insert(NewEvent offered, StreamId stream, long streamSeq, string occurred)
    {
        long seq = _headSeq + 1;
        byte[] payload = offered.Payload.ToArray();
        Sha256Digest payloadHash = Sha256Digest.Compute(payload);
        Sha256Digest hash = EventChain.ComputeHash(
            _headHash,
            new ChainedEvent(new Seq(seq), Epoch, stream, streamSeq, offered.Type, offered.SchemaVersion, occurred, payloadHash));

        _tables.Events.Insert(new StoredEvent(
            seq,
            TypedId.Format(offered.Id),
            Epoch.Value,
            stream.Value,
            streamSeq,
            offered.Type,
            offered.SchemaVersion,
            occurred,
            offered.CausationId is { } causation ? TypedId.Format(causation) : null,
            offered.CorrelationId,
            payload,
            payloadHash.ToArray(),
            _headHash.ToArray(),
            hash.ToArray()));
        _headSeq = seq;
        _headHash = hash;
    }
}
