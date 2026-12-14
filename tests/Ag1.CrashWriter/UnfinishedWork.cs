using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal;

namespace Ag1.CrashWriter;

/// <summary>
/// <c>--unfinished</c>: leaves in the journal every kind of work design spec AC-1.15 makes terminal after a kill,
/// then waits to be killed. Four sessions (two active, one suspended, one closed); in one of them an operation in
/// each of <c>Proposed</c>, <c>AwaitingApproval</c> (approval requested, and approval granted), <c>Authorized</c>
/// (ticket unconsumed) and <c>Started</c>, one that succeeded and one that was denied; and one stored blob. It prints
/// <c>UNFINISHED &lt;name&gt; &lt;id&gt;</c> for each, then <c>READY</c>.
/// </summary>
internal static class UnfinishedWork
{
    private static readonly Sha256Digest Action = Sha256Digest.Compute("crash-writer action"u8);

    public static async Task RunAsync(JournalWriter writer, IIdSource ids)
    {
        // The policy the journal has before any policy event: approvals count only under the policy's own revision (revision 19, S-P3-24).
        PolicyRevision policy = PolicyDocument.Default.Revision;
        Session busy = await Session.CreateAsync(writer, ids, policy);
        Session idle = await Session.CreateAsync(writer, ids, policy);
        Session suspended = await Session.CreateAsync(writer, ids, policy);
        await suspended.AppendAsync(new SessionSuspended(SuspendReason.Bug));
        Session closed = await Session.CreateAsync(writer, ids, policy);
        await closed.AppendAsync(new SessionClosed());

        OperationId proposed = await busy.ProposeAsync();
        OperationId awaitingRequested = await busy.ProposeAsync();
        ApprovalId requested = await busy.AskAsync(awaitingRequested);
        OperationId awaitingGranted = await busy.ProposeAsync();
        ApprovalId granted = await busy.AskAsync(awaitingGranted);
        await busy.AppendAsync(new ApprovalGranted(granted));
        OperationId authorized = await busy.ProposeAsync();
        TicketId liveTicket = await busy.AuthorizeAsync(authorized);
        OperationId started = await busy.ProposeAsync();
        TicketId usedTicket = await busy.AuthorizeAsync(started);
        await busy.AppendAsync(new TicketConsumed(usedTicket, started, Action), new OpStarted(started, usedTicket));
        OperationId succeeded = await busy.ProposeAsync();
        TicketId succeededTicket = await busy.AuthorizeAsync(succeeded);
        await busy.AppendAsync(new TicketConsumed(succeededTicket, succeeded, Action), new OpStarted(succeeded, succeededTicket));
        await busy.AppendAsync(new OpSucceeded(succeeded, Sha256Digest.Compute("receipt"u8), EffectCertainty.Committed));
        OperationId denied = await busy.ProposeAsync();
        await busy.AppendAsync(new OpDenied(denied, "policy"));

        // A stored blob, so that the blob tree has a file the comparison of AC-1.15 must find unchanged.
        BlobReference blob;
        using (var content = new MemoryStream(Encoding.UTF8.GetBytes("crash-writer blob")))
        {
            blob = await writer.Blobs.PutAsync(content, CancellationToken.None);
        }

        foreach ((string name, object id) in new (string, object)[]
        {
            ("busy", busy.Id), ("idle", idle.Id), ("suspended", suspended.Id), ("closed", closed.Id), ("blob", blob.Digest),
            ("proposed", proposed), ("awaiting-requested", awaitingRequested), ("awaiting-granted", awaitingGranted),
            ("authorized", authorized), ("started", started), ("succeeded", succeeded), ("denied", denied),
            ("requested-approval", requested), ("granted-approval", granted), ("live-ticket", liveTicket), ("used-ticket", usedTicket),
        })
        {
            await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"UNFINISHED {name} {id}"));
        }

        await Console.Out.WriteLineAsync("READY");
        await Console.Out.FlushAsync();

        // The process is killed here, with the epoch open, exactly as a crash leaves it.
        await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
    }

    /// <summary>One session's stream, appended to one batch at a time.</summary>
    private sealed class Session
    {
        private readonly JournalWriter _writer;
        private readonly IIdSource _ids;
        private readonly PolicyRevision _policy;
        private StreamVersion _version = StreamVersion.Empty;

        private Session(JournalWriter writer, IIdSource ids, PolicyRevision policy, SessionId id)
        {
            _writer = writer;
            _ids = ids;
            _policy = policy;
            Id = id;
        }

        public SessionId Id { get; }

        public static async Task<Session> CreateAsync(JournalWriter writer, IIdSource ids, PolicyRevision policy)
        {
            var session = new Session(writer, ids, policy, SessionId.New(ids));
            await session.AppendAsync(new SessionCreated(WorkspaceId.New(ids), policy));
            return session;
        }

        public async Task AppendAsync(params EventPayload[] payloads)
        {
            NewEvent[] events = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(_ids), payload))];
            AppendReceipt receipt = await _writer.AppendAsync(new AppendBatch(StreamId.ForSession(Id), _version, events), CancellationToken.None);
            _version = receipt.NewVersion;
        }

        public async Task<OperationId> ProposeAsync()
        {
            OperationId operation = OperationId.New(_ids);
            await AppendAsync(new OpProposed(operation, "tool", Sha256Digest.Compute(Encoding.UTF8.GetBytes("key " + operation)), Action));
            return operation;
        }

        public async Task<ApprovalId> AskAsync(OperationId operation)
        {
            ApprovalId approval = ApprovalId.New(_ids);
            await AppendAsync(new OpApprovalRequired(operation), new ApprovalRequested(approval, operation, Action, 0, _policy));
            return approval;
        }

        public async Task<TicketId> AuthorizeAsync(OperationId operation)
        {
            TicketId ticket = TicketId.New(_ids);
            await AppendAsync(
                new OpAuthorized(operation, AuthorizationBasis.Policy),
                new TicketIssued(ticket, operation, Action, TimeProvider.System.GetUtcNow() + TimeSpan.FromMinutes(10)));
            return ticket;
        }
    }
}
