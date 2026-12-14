using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Ag1.Testing.Journals;

/// <summary>
/// Drives one session stream the way the kernel will (design spec §7.3.3): it tracks the stream version and the
/// session's workspace and policy state, and offers the journal-first steps as one call each.
/// </summary>
public sealed class SessionScript
{
    private readonly IJournalWriter _writer;
    private readonly IIdSource _ids;
    private readonly FakeTimeProvider _clock;

    private SessionScript(IJournalWriter writer, IIdSource ids, FakeTimeProvider clock, SessionId sessionId, PolicyRevision policy)
    {
        _writer = writer;
        _ids = ids;
        _clock = clock;
        SessionId = sessionId;
        Stream = StreamId.ForSession(sessionId);
        Policy = policy;
    }

    /// <summary>The session being driven.</summary>
    public SessionId SessionId { get; }

    /// <summary>The session's stream.</summary>
    public StreamId Stream { get; }

    /// <summary>The stream version after the last successful append.</summary>
    public StreamVersion Version { get; set; }

    /// <summary>The session's workspace mutation counter as this script believes it to be.</summary>
    public long WorkspaceMutationSeq { get; private set; }

    /// <summary>The session's policy revision as this script believes it to be.</summary>
    public PolicyRevision Policy { get; private set; }

    /// <summary>The workspace the session was created in.</summary>
    public WorkspaceId WorkspaceId { get; private init; }

    /// <summary>The action digest used when a step is not given one.</summary>
    public static Sha256Digest DefaultAction { get; } = Sha256Digest.Compute("default action"u8);

    /// <summary>
    /// Creates a session and returns a script positioned after <c>session.created</c>. The session works under
    /// <paramref name="policyRevision"/>, by default the policy the journal has before any policy event: an approval is
    /// granted and consumed only under the policy's own revision (revision 19, S-P3-24).
    /// </summary>
    public static async Task<SessionScript> CreateAsync(IJournalWriter writer, IIdSource ids, FakeTimeProvider clock, PolicyRevision? policyRevision = null)
    {
        PolicyRevision policy = policyRevision ?? PolicyDocument.Default.Revision;
        var script = new SessionScript(writer, ids, clock, SessionId.New(ids), policy) { WorkspaceId = WorkspaceId.New(ids) };
        await script.AppendAsync(new SessionCreated(script.WorkspaceId, policy));
        return script;
    }

    /// <summary>
    /// A script for the not yet created session <paramref name="sessionId"/> in this session's workspace, under its
    /// policy: a subagent's child session (journal schema 6), whose <c>session.created</c> the test appends itself.
    /// </summary>
    public SessionScript ForNewSession(SessionId sessionId) => new(_writer, _ids, _clock, sessionId, Policy) { WorkspaceId = WorkspaceId };

    /// <summary>Continues an existing session with another writer (for example after a reopen).</summary>
    public SessionScript ContinueWith(IJournalWriter writer) =>
        new(writer, _ids, _clock, SessionId, Policy) { Version = Version, WorkspaceMutationSeq = WorkspaceMutationSeq, WorkspaceId = WorkspaceId };

    /// <summary>Turns payloads into events with fresh identifiers.</summary>
    public IReadOnlyList<NewEvent> Events(params EventPayload[] payloads) =>
        [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(_ids), payload))];

    /// <summary>Appends one atomic batch at the tracked version and advances it.</summary>
    public async Task<AppendReceipt> AppendAsync(params EventPayload[] payloads)
    {
        AppendReceipt receipt = await _writer.AppendAsync(
            new AppendBatch(Stream, Version, Events(payloads)),
            TestContext.Current.CancellationToken);
        Version = receipt.NewVersion;
        foreach (EventPayload payload in payloads)
        {
            if (!receipt.WasReplay)
            {
                Track(payload);
            }
        }

        return receipt;
    }

    /// <summary>Step 1: <c>op.proposed</c>.</summary>
    public async Task<OperationId> ProposeAsync(Sha256Digest? action = null, Sha256Digest? idempotencyKey = null, string kind = "tool", ContainmentTier? tier = null)
    {
        OperationId operation = OperationId.New(_ids);
        Sha256Digest key = idempotencyKey ?? Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes("key " + operation));
        await AppendAsync(new OpProposed(operation, kind, key, action ?? DefaultAction, tier));
        return operation;
    }

    /// <summary>Step 2a: <c>op.authorized{Policy}</c> and <c>ticket.issued</c>.</summary>
    public async Task<TicketId> AuthorizeByPolicyAsync(OperationId operation, Sha256Digest? action = null, TimeSpan? ticketLifetime = null)
    {
        TicketId ticket = TicketId.New(_ids);
        await AppendAsync(
            new OpAuthorized(operation, AuthorizationBasis.Policy),
            new TicketIssued(ticket, operation, action ?? DefaultAction, _clock.GetUtcNow() + (ticketLifetime ?? TimeSpan.FromSeconds(60))));
        return ticket;
    }

    /// <summary>Step 2b: <c>op.approval_required</c> and <c>approval.requested</c>.</summary>
    public async Task<ApprovalId> AskAsync(OperationId operation, Sha256Digest? action = null)
    {
        ApprovalId approval = ApprovalId.New(_ids);
        await AppendAsync(
            new OpApprovalRequired(operation),
            new ApprovalRequested(approval, operation, action ?? DefaultAction, WorkspaceMutationSeq, Policy));
        return approval;
    }

    /// <summary>Step 3 (granted): <c>approval.consumed</c>, <c>op.authorized{Approval}</c> and <c>ticket.issued</c> in one batch.</summary>
    public async Task<TicketId> ConsumeApprovalAsync(ApprovalId approval, OperationId operation, Sha256Digest? action = null)
    {
        TicketId ticket = TicketId.New(_ids);
        await AppendAsync(
            new ApprovalConsumed(approval, operation, action ?? DefaultAction),
            new OpAuthorized(operation, AuthorizationBasis.Approval, approval),
            new TicketIssued(ticket, operation, action ?? DefaultAction, _clock.GetUtcNow() + TimeSpan.FromSeconds(60)));
        return ticket;
    }

    /// <summary>Step 4: <c>ticket.consumed</c> and <c>op.started</c> in one batch.</summary>
    public Task<AppendReceipt> StartAsync(OperationId operation, TicketId ticket, Sha256Digest? action = null) =>
        AppendAsync(new TicketConsumed(ticket, operation, action ?? DefaultAction), new OpStarted(operation, ticket));

    /// <summary>Steps 1, 2a and 4: an operation that policy allows, taken to <c>Started</c>.</summary>
    public async Task<OperationId> StartNewOperationAsync(string kind = "tool", ContainmentTier? tier = null)
    {
        OperationId operation = await ProposeAsync(kind: kind, tier: tier);
        TicketId ticket = await AuthorizeByPolicyAsync(operation);
        await StartAsync(operation, ticket);
        return operation;
    }

    /// <summary>Step 5: <c>op.succeeded</c>.</summary>
    public Task<AppendReceipt> SucceedAsync(OperationId operation, Sha256Digest? result = null) =>
        AppendAsync(new OpSucceeded(operation, result ?? Sha256Digest.Compute("receipt"u8), EffectCertainty.Committed));

    private void Track(EventPayload payload)
    {
        switch (payload)
        {
            case SessionWorkspaceMutated:
                WorkspaceMutationSeq++;
                break;
            case SessionPolicyChanged changed:
                Policy = changed.PolicyRevision;
                break;
            default:
                break;
        }
    }
}
