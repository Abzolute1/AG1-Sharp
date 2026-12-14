using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Support;

/// <summary>
/// Base for tests that need an open journal with one active session. Each test gets its own directory, clock and
/// identifier sequence.
/// </summary>
public abstract class OpenJournalTest : IAsyncLifetime
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected TempJournal Journal { get; } = TempJournal.Create();

    protected JournalWriter Writer { get; private set; } = null!;

    protected SessionScript Session { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Writer = await Journal.OpenWriterAsync();
        Session = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
    }

    public async ValueTask DisposeAsync()
    {
        await Writer.DisposeAsync();
        Journal.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Closes the writer cleanly and opens a new one: a new epoch, with recovery applied.</summary>
    protected async Task ReopenAsync()
    {
        await Writer.DisposeAsync();
        Writer = await Journal.OpenWriterAsync();
        Session = Session.ContinueWith(Writer);
        await using JournalReader reader = Journal.OpenReader();
        Session.Version = await reader.GetStreamVersionAsync(Session.Stream, Ct);
    }

    /// <summary>Asserts that appending <paramref name="payloads"/> as one batch fails with <paramref name="code"/> and appends nothing.</summary>
    protected Task<Ag1Exception> RejectedAsync(ErrorCode code, params EventPayload[] payloads) =>
        JournalAssert.RejectedAsync(Journal, code, () => Session.AppendAsync(payloads));

    protected async Task<SessionRow> SessionRowAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindSessionAsync(Session.SessionId, Ct))!;
    }

    protected async Task<OperationRow> OperationAsync(OperationId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindOperationAsync(id, Ct))!;
    }

    protected async Task<ApprovalRow> ApprovalAsync(ApprovalId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindApprovalAsync(id, Ct))!;
    }

    protected async Task<TicketRow> TicketAsync(TicketId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindTicketAsync(id, Ct))!;
    }
}
