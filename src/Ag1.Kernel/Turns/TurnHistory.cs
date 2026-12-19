using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>Commits a turn's model messages and the facts that produced them, including owner updates between requests.</summary>
internal sealed class TurnHistory(SessionJournal journal, KernelPorts ports, ContextAssembler assembler)
{
    private const int EventsPerBatch = 200;

    public Task RecordAsync(TurnId turn, params EventPayload[] facts) => AppendAsync(assembler.TakeUnrecorded(turn), facts);

    public async Task SteerAsync(TurnId turn, int after, string text)
    {
        assembler.AddUpdate(text);
        try
        {
            PendingRecords pending = assembler.TakeUnrecorded(turn);
            if (pending.Recorded is not [ContextRecorded { Messages.Count: 1 } entry])
            {
                throw new InvalidOperationException("A steering message cannot be recorded before the previous batch has settled.");
            }

            pending.Recorded[0] = entry with { SteeredAfter = after };
            await AppendAsync(pending, []).ConfigureAwait(false);
        }
        catch
        {
            assembler.DropLast();
            throw;
        }
    }

    /// <summary>
    /// Stores and journals every message that was just produced, together with the fact it was produced from
    /// (design spec §7.12.5, CV-8): the bytes go to the blob store first, then one batch names the fact and
    /// the messages together. When a session records a long conversation for the first time, there can be more
    /// artifacts than that batch holds; those go ahead in batches of their own.
    /// </summary>
    private async Task AppendAsync(PendingRecords pending, EventPayload[] facts)
    {
        await Task.WhenAll(pending.Blobs.Select(content => ReceiptStore.StoreAsync(ports.Blobs, content))).ConfigureAwait(false);
        pending.MarkStored();
        EventPayload[] artifacts = [.. pending.Artifacts];
        int ahead = Math.Max(0, facts.Length + artifacts.Length + pending.Recorded.Count - EventsPerBatch);
        foreach (EventPayload[] chunk in artifacts.Take(ahead).Chunk(EventsPerBatch))
        {
            await journal.AppendAsync(chunk).ConfigureAwait(false);
        }

        EventPayload[] batch = [.. facts, .. artifacts.Skip(ahead), .. pending.Recorded];
        if (batch.Length > 0)
        {
            await journal.AppendAsync(batch).ConfigureAwait(false);
        }
    }
}
