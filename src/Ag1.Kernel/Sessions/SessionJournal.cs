using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The one way a session's events are written (design spec §7.1 CO-1, CO-2). A batch is appended at the
/// version the session's record is at; when the journal has accepted it, and only then, the record applies it.
/// Recording is never cancelled: an event that describes something that happened is written even while the
/// turn it belongs to is being cancelled.
/// </summary>
internal sealed class SessionJournal
{
    private const int PageSize = 1_000;

    private readonly IJournalWriter _writer;
    private readonly IJournalReader _reader;
    private readonly IIdSource _ids;

    public SessionJournal(IJournalWriter writer, IJournalReader reader, IIdSource ids, SessionRecord record)
    {
        _writer = writer;
        _reader = reader;
        _ids = ids;
        Record = record;
    }

    /// <summary>The session's record, in step with the journal unless <see cref="Stale"/>.</summary>
    public SessionRecord Record { get; private set; }

    /// <summary>
    /// Whether an event the journal accepted could not be applied to <see cref="Record"/>, which may then lack it and what came
    /// after it in its batch while its version says otherwise (audit 2026-12-02, part 6). <see cref="ReloadAsync"/> mends it.
    /// </summary>
    public bool Stale { get; private set; }

    /// <summary>The writer epoch every event of this object is appended in.</summary>
    public Epoch Epoch => _writer.Epoch;

    /// <summary>Rebuilds a session's record from its stream.</summary>
    public static async ValueTask<SessionRecord> LoadAsync(IJournalReader reader, SessionId sessionId, CancellationToken cancellationToken)
    {
        var record = new SessionRecord(sessionId);
        await ReadForwardAsync(reader, record, cancellationToken).ConfigureAwait(false);
        return record;
    }

    /// <summary>The calls the repetition guard watches until their outcome (plan revision 47, R11).</summary>
    public Goals.GuardWatch Guard { get; } = new();

    /// <summary>Applies whatever was appended to the session's stream since the record last looked.</summary>
    public async ValueTask RefreshAsync()
    {
        try
        {
            await ReadForwardAsync(_reader, Record, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is not JournalException)
        {
            Stale = true;
            throw;
        }
    }

    /// <summary>Drops the record and rebuilds it from the journal, as opening the session after a restart does.</summary>
    public async ValueTask ReloadAsync(CancellationToken cancellationToken)
    {
        Record = await LoadAsync(_reader, Record.SessionId, cancellationToken).ConfigureAwait(false);
        Stale = false;
    }

    /// <summary>
    /// Appends <paramref name="payloads"/> as one atomic batch and applies them to the record. If something else
    /// was written to the stream in the meantime, the record takes that in first and the batch is offered once
    /// more; the journal's own rules then decide whether it still holds (§7.2, <c>Conflict</c>).
    /// </summary>
    public async ValueTask<AppendReceipt> AppendAsync(params EventPayload[] payloads)
    {
        if (Tap is { } before)
        {
            await before.BeforeAsync(payloads).ConfigureAwait(false);
        }

        AppendReceipt receipt;
        try
        {
            receipt = await AppendOnceAsync(payloads).ConfigureAwait(false);
        }
        catch (JournalException conflict) when (conflict.Code == ErrorCodes.ConcurrencyConflict)
        {
            await RefreshAsync().ConfigureAwait(false);
            receipt = await AppendOnceAsync(payloads).ConfigureAwait(false);
        }

        if (Tap is { } after)
        {
            await after.AfterAsync(payloads).ConfigureAwait(false);
        }

        return receipt;
    }

    /// <summary>What sees this session's batches before and after they are appended: a child's supervisor (plan revision 52, T5).</summary>
    public IJournalTap? Tap { get; set; }

    private static async ValueTask ReadForwardAsync(IJournalReader reader, SessionRecord record, CancellationToken cancellationToken)
    {
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(record.Stream, record.Version, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                record.Apply(EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span), stored.OccurredUtc, stored.Seq.Value, stored.Epoch.Value);
                record.Version = new StreamVersion(stored.StreamSeq);
            }

            if (page.Count < PageSize)
            {
                return;
            }
        }
    }

    private async ValueTask<AppendReceipt> AppendOnceAsync(EventPayload[] offered)
    {
        // The goal's budget rides on the batch that starts or ends what it pays for (plan revision 47, R3).
        EventPayload[] payloads = Goals.BudgetBatches.Augment(Record, Guard.Augment(offered, out Action appended), _ids);
        NewEvent[] events = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(_ids), payload))];
        AppendReceipt receipt = await _writer.AppendAsync(new AppendBatch(Record.Stream, Record.Version, events), CancellationToken.None).ConfigureAwait(false);
        Record.Version = receipt.NewVersion;
        appended();
        if (!receipt.WasReplay)
        {
            try
            {
                for (int index = 0; index < payloads.Length; index++)
                {
                    Record.Apply(payloads[index], receipt.OccurredUtc, receipt.FirstSeq.Value + index, _writer.Epoch.Value);
                }
            }
            catch
            {
                // The journal holds the batch and the record's version says so; what the record holds of it is not known.
                Stale = true;
                throw;
            }
        }

        return receipt;
    }
}
