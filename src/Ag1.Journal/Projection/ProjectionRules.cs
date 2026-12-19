using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Applies one session-, workspace- or policy-stream event to the projections, enforcing its preconditions
/// (design spec §7.3.4, P2.4 contract 8, P3.4 contract 11, P4.4 contract 19; host-control approvals, P3.5
/// batch 3).
/// The same code runs when an event is appended and when stored events are replayed to rebuild projections.
/// </summary>
internal static class ProjectionRules
{
    public static ApplyOutcome Apply(EventPayload payload, in EventContext context, JournalTables tables)
    {
        if (context.Stream.Kind is StreamKind.Workspace or StreamKind.Policy && ControlApprovalRules.Handles(payload))
        {
            ControlApprovalRules.Apply(payload, context, tables);
            return ApplyOutcome.Applied;
        }

        if (context.Stream.Kind == StreamKind.Workspace)
        {
            WorkspaceRules.Apply(payload, context, tables);

            // A toolchain's grant and revoke pay for the question journaled under the workspace grant's subject on a stream
            // drawn for it (audit 2026-12-02, C4; ApprovalSubjects.JournalSubjectOf): schema 10 has no subject of their own.
            if (payload is (WorkspaceGranted or ToolchainGranted or ToolchainRevoked) && !context.Replaying)
            {
                context.Batch.ControlApplied(ApprovalSubjects.WorkspaceGrant);
            }

            return ApplyOutcome.Applied;
        }

        if (context.Stream.Kind == StreamKind.Policy && payload is MemoryWritten written)
        {
            // The owner's own memory write (schema 18): no host-control approval pays for it, and none is spent.
            MemoryRules.OwnerWrite(written, context, tables);
            return ApplyOutcome.Applied;
        }

        if (context.Stream.Kind == StreamKind.Policy && McpRules.Handles(payload))
        {
            string? subject = McpRules.Apply(payload, context, tables);
            if (!context.Replaying && subject is not null)
            {
                context.Batch.ControlApplied(subject);
            }

            return ApplyOutcome.Applied;
        }

        if (context.Stream.Kind == StreamKind.Policy)
        {
            PolicyRules.Apply(payload, context, tables);
            if (!context.Replaying)
            {
                context.Batch.ControlApplied(ApprovalSubjects.PolicySet);
            }

            return ApplyOutcome.Applied;
        }

        if (!context.Stream.TryGetSessionId(out SessionId sessionId))
        {
            throw Reject.Precondition("Session events belong on a session stream.");
        }

        SessionRow session;
        ApplyOutcome outcome = ApplyOutcome.Applied;
        if (payload is SessionCreated created)
        {
            session = SessionRules.Create(created, sessionId, context, tables);
        }
        else
        {
            SessionRow before = tables.Sessions.Find(sessionId) ?? throw Reject.NotFound($"Session {sessionId}");
            session = ApplyToSession(payload, before, context, tables, out outcome);
        }

        if (outcome.ReplayOf is null)
        {
            tables.Sessions.Update(session with { LastSeq = context.Seq });
        }

        return outcome;
    }

    private static SessionRow ApplyToSession(
        EventPayload payload,
        SessionRow session,
        in EventContext context,
        JournalTables tables,
        out ApplyOutcome outcome)
    {
        outcome = ApplyOutcome.Applied;
        switch (payload)
        {
            case SessionImageCreated image:
                TurnRules.Image(image, session, context, tables);
                return session;
            case SessionSuspended:
                return SessionRules.Transition(session, SessionTrigger.Suspend);
            case SessionResumed:
                // A session is active only in the epoch that created or resumed it: recovery suspends every other one.
                return SessionRules.Transition(session, SessionTrigger.Resume) with { EpochLastActive = context.Epoch };
            case SessionClosed:
                return SessionRules.Transition(session, SessionTrigger.Close);
            case SessionWorkspaceMutated mutated:
                return SessionRules.WorkspaceMutated(mutated, session, tables);
            case SessionPolicyChanged changed:
                return SessionRules.PolicyChanged(changed, session);
            case SessionModeChanged changed:
                return SessionRules.ModeChanged(changed, session, context, tables);
            case SessionTainted tainted:
                return TurnRules.Taint(tainted, session, tables);
            case SessionCreated:
                throw Reject.AlreadyExists($"Session {session.SessionId}");
            case ContextCompiled compiled:
                return TurnRules.Compile(compiled, session, context, tables);
            case ContextRebased rebased:
                return ContextRules.Rebase(rebased, session, context, tables);
            case ContextRecorded recorded:
                return ContextRules.Append(recorded, session, context, tables);
            case ContextMigrated migrated:
                ContextRules.Migrate(migrated, session, context, tables);
                return session;
            case ContextCalibrated calibrated:
                ContextRules.Calibrate(calibrated, session, tables);
                return session;
            case ContextCalibrationSeeded seeded:
                ContextRules.Seed(seeded, session, tables);
                return session;
            case ContextReduced reduced:
                ContextRules.Reduce(reduced, session, context, tables);
                return session;
            case ArtifactRecorded recorded:
                ContextRules.Record(recorded, session, context, tables);
                return session;
            case McpCalled called:
                McpRules.Called(called, session, tables);
                return session;
            case ModelUsageRecorded usage:
                UsageRules.Record(usage, session, context, tables);
                return session;
            case OfferMade made:
                OfferRules.Made(made, session, tables);
                return session;
            case OfferAnswered answered:
                OfferRules.Answered(answered, session, tables);
                return session;
            case TurnStarted or TurnModelRequested or TurnModelResponded or TurnRetryScheduled or TurnResponseDiscarded or TurnEnded:
                ApplyToTurn(payload, session, context, tables);
                return session;
            default:
                if (ControlApprovalRules.HandlesOnSession(payload, tables))
                {
                    ControlApprovalRules.Apply(payload, context, tables);
                    return session;
                }

                if (!FamilyRules.TryApply(payload, session, context, tables))
                {
                    outcome = ApplyToOperation(payload, session, context, tables);
                }

                return session;
        }
    }

    private static void ApplyToTurn(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case TurnStarted started:
                TurnRules.Start(started, session, context, tables);
                break;
            case TurnModelRequested requested:
                TurnRules.Request(requested, session, tables);
                break;
            case TurnModelResponded responded:
                TurnRules.Respond(responded, session, context, tables);
                break;
            case TurnRetryScheduled retry:
                TurnRules.Retry(retry, session, tables);
                break;
            case TurnResponseDiscarded discarded:
                TurnRules.Discard(discarded, session, tables);
                break;
            case TurnEnded ended:
                TurnRules.End(ended, session, context, tables);
                break;
            default:
                throw Reject.Precondition($"'{EventRegistry.DescriptorOf(payload).Type}' is not a turn event.");
        }
    }

    private static ApplyOutcome ApplyToOperation(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case OpProposed proposed:
                return OperationRules.Propose(proposed, session, context, tables);
            case OpSucceeded succeeded:
                return OperationRules.Settle(
                    new OperationRules.SettleRequest(succeeded.OperationId, OperationTrigger.Succeed, succeeded.ResultDigest, succeeded.Effect),
                    session,
                    context,
                    tables);
            case OpFailed failed:
                return OperationRules.Fail(failed, session, context, tables);
            case OpApprovalRequired required:
                OperationRules.Move(required.OperationId, OperationTrigger.RequireApproval, session, context, tables);
                break;
            case OpAuthorized authorized:
                OperationRules.Authorize(authorized, session, context, tables);
                break;
            case OpDenied denied:
                OperationRules.Deny(denied, session, context, tables);
                break;
            case OpExpired expired:
                OperationRules.Move(expired.OperationId, OperationTrigger.Expire, session, context, tables);
                break;
            case OpVoided voided:
                OperationRules.Move(voided.OperationId, OperationTrigger.Void, session, context, tables);
                break;
            case OpStarted started:
                OperationRules.Start(started, session, context, tables);
                break;
            case OpCancelled cancelled:
                OperationRules.Cancel(cancelled, session, context, tables);
                break;
            case OpInterrupted interrupted:
                OperationRules.Interrupt(interrupted, session, context, tables);
                break;
            case OpEffectResolved resolved:
                OperationRules.ResolveEffect(resolved, session, context, tables);
                break;
            default:
                ApplyToAuthority(payload, session, context, tables);
                break;
        }

        return ApplyOutcome.Applied;
    }

    private static void ApplyToAuthority(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case ApprovalRequested requested:
                ApprovalRules.Request(requested, session, context, tables);
                break;
            case ApprovalGranted granted:
                ApprovalRules.Grant(granted, session, context, tables);
                break;
            case ApprovalDenied denied:
                ApprovalRules.End(denied.ApprovalId, ApprovalTrigger.Deny, session, context, tables);
                break;
            case ApprovalExpired expired:
                ApprovalRules.End(expired.ApprovalId, ApprovalTrigger.Expire, session, context, tables);
                break;
            case ApprovalVoided voided:
                ApprovalRules.End(voided.ApprovalId, ApprovalTrigger.Void, session, context, tables);
                break;
            case ApprovalConsumed consumed:
                ApprovalRules.Consume(consumed, session, context, tables);
                break;
            case TicketIssued issued:
                TicketRules.Issue(issued, session, context, tables);
                break;
            case TicketConsumed consumed:
                TicketRules.Consume(consumed, session, context, tables);
                break;
            case TicketVoided voided:
                TicketRules.Void(voided, session, context, tables);
                break;
            default:
                ApplyToEgress(payload, session, context, tables);
                break;
        }
    }

    private static void ApplyToEgress(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case EgressRequested requested:
                EgressRules.Request(requested, session, context, tables);
                break;
            case EgressCompleted completed:
                EgressRules.Complete(completed, session, context, tables);
                break;
            case EgressDenied denied:
                EgressRules.Deny(denied, session, context, tables);
                break;
            case EgressFailed failed:
                EgressRules.Fail(failed, session, context, tables);
                break;
            default:
                throw Reject.Precondition($"'{EventRegistry.DescriptorOf(payload).Type}' is not a session event.");
        }
    }
}
