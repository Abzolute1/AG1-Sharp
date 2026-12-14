using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The rules of <c>memory.written</c>, design spec P4.4 contract 4 (plan revision 35, schema 6 D4): one versioned
/// document per scope, changed only by compare-and-swap on its current digest, stored as a blob, at most 40 active
/// entries; written by a started operation of the session, for its own workspace or for the user, and the user's
/// document only by an operation the user approved. Every refusal leaves the journal as it was.
/// </summary>
public sealed class MemoryProjectionTests : OpenJournalTest
{
    private static readonly MemoryId Entry = new(7);

    private string WorkspaceScope => "workspace/" + Session.WorkspaceId;

    [Fact]
    public async Task A_document_advances_one_version_at_a_time_by_compare_and_swap()
    {
        Sha256Digest first = await DocumentAsync("v1");
        Sha256Digest second = await DocumentAsync("v2");
        OperationId operation = await Session.StartNewOperationAsync();

        AppendReceipt one = await Session.AppendAsync(Workspace(operation, 1, first, previous: null, added: [Entry]));
        Assert.Equal(new MemoryDocRow(WorkspaceScope, 1, first, 1, one.FirstSeq), await MemoryAsync(WorkspaceScope));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ConcurrencyConflict, () => Session.AppendAsync(Workspace(operation, 2, second, previous: second, updated: [Entry])));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ConcurrencyConflict, () => Session.AppendAsync(Workspace(operation, 3, second, previous: first, updated: [Entry])));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ConcurrencyConflict, () => Session.AppendAsync(Workspace(operation, 1, second, previous: null, updated: [Entry])));

        AppendReceipt two = await Session.AppendAsync(Workspace(operation, 2, second, previous: first, updated: [Entry]));
        Assert.Equal(new MemoryDocRow(WorkspaceScope, 2, second, 1, two.FirstSeq), await MemoryAsync(WorkspaceScope));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_first_version_names_no_previous_digest()
    {
        Sha256Digest first = await DocumentAsync("v1");
        OperationId operation = await Session.StartNewOperationAsync();

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ConcurrencyConflict, () => Session.AppendAsync(Workspace(operation, 1, first, previous: first, added: [Entry])));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.ConcurrencyConflict, () => Session.AppendAsync(Workspace(operation, 2, first, previous: null, added: [Entry])));
    }

    [Fact]
    public async Task The_users_document_is_written_only_by_an_operation_the_user_approved()
    {
        Sha256Digest document = await DocumentAsync("user v1");
        OperationId byPolicy = await Session.StartNewOperationAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, User(byPolicy, document));

        OperationId approved = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(approved);
        await Session.AppendAsync(new ApprovalGranted(approval));
        TicketId ticket = await Session.ConsumeApprovalAsync(approval, approved);
        await Session.StartAsync(approved, ticket);
        AppendReceipt written = await Session.AppendAsync(User(approved, document));

        Assert.Equal(new MemoryDocRow("user", 1, document, 1, written.FirstSeq), await MemoryAsync("user"));

        // Another operation's approval approves nothing of this one.
        OperationId alsoByPolicy = await Session.StartNewOperationAsync();
        await RejectedAsync(ErrorCodes.PreconditionViolated, User(alsoByPolicy, document));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_write_is_made_only_by_a_started_operation_of_the_session()
    {
        Sha256Digest document = await DocumentAsync("v1");
        OperationId proposed = await Session.ProposeAsync();
        OperationId settled = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(settled);
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace(proposed, 1, document, previous: null, added: [Entry]));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace(settled, 1, document, previous: null, added: [Entry]));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace(theirs, 1, document, previous: null, added: [Entry]));
        await RejectedAsync(ErrorCodes.EntityNotFound, Workspace(OperationId.New(Journal.Ids), 1, document, previous: null, added: [Entry]));
    }

    [Fact]
    public async Task A_write_names_its_own_scope_a_stored_document_and_each_entry_it_changes_once()
    {
        Sha256Digest document = await DocumentAsync("v1");
        OperationId operation = await Session.StartNewOperationAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace(operation, 1, document, previous: null, added: [Entry]) with { WorkspaceId = WorkspaceId.New(Journal.Ids) });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace(operation, 1, document, previous: null, added: [Entry]) with { WorkspaceId = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace(operation, 1, document, previous: null, added: [Entry]) with { Scope = MemoryScope.User });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace(operation, 1, document, previous: null, added: [Entry]) with { Scope = MemoryScope.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace(operation, 1, document, previous: null));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Workspace(operation, 1, document, previous: null, added: [Entry], archived: [Entry]));
        await RejectedAsync(ErrorCodes.EntityNotFound, Workspace(operation, 1, Sha256Digest.Compute("never stored"u8), previous: null, added: [Entry]));
        await RejectedAsync(ErrorCodes.ProjectionCapacity, Workspace(operation, 1, document, previous: null, added: [Entry]) with { ActiveEntries = 41 });
        await RejectedAsync(ErrorCodes.ProjectionCapacity, Workspace(operation, 1, document, previous: null, added: [Entry]) with { ActiveEntries = -1 });

        await Session.AppendAsync(Workspace(operation, 1, document, previous: null, added: [Entry]) with { ActiveEntries = 40 });
    }

    [Fact]
    public async Task The_memory_of_a_closed_session_is_not_written()
    {
        Sha256Digest document = await DocumentAsync("v1");
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, Workspace(operation, 1, document, previous: null, added: [Entry]));
    }

    private MemoryWritten Workspace(OperationId operation, int version, Sha256Digest digest, Sha256Digest? previous, MemoryId[]? added = null, MemoryId[]? updated = null, MemoryId[]? archived = null) =>
        new(MemoryScope.Workspace, version, digest, 1, added ?? [], updated ?? [], archived ?? [], Session.WorkspaceId, previous, operation);

    private static MemoryWritten User(OperationId operation, Sha256Digest digest) =>
        new(MemoryScope.User, 1, digest, 1, [Entry], [], [], OperationId: operation);

    private async Task<Sha256Digest> DocumentAsync(string text)
    {
        using var content = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return (await Writer.Blobs.PutAsync(content, Ct)).Digest;
    }

    private async Task<MemoryDocRow?> MemoryAsync(string scope)
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.FindMemoryAsync(scope, Ct);
    }
}
