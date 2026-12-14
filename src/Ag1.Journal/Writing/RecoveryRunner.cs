using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Recovery;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Projection;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Writing;

/// <summary>
/// The recovery transaction (design spec §7.4 step 4). In one transaction it advances the epoch - which fences
/// every earlier writer, ticket and approval - marks the previous epoch, makes all unfinished work terminal as
/// decided by the pure <see cref="RecoveryPlanner"/>, and records what it did. If anything fails, nothing changed.
/// </summary>
internal static class RecoveryRunner
{
    /// <summary>Why recovery abandons a compaction an earlier writer left reserved.</summary>
    public const string AbandonedByRecovery = "The writer that reserved it ended; recovery abandoned it.";

    public static RecoveryCounts Run(
        JournalTables tables,
        EventAppender appender,
        JournalOptions options,
        IIdSource ids,
        DateTimeOffset now,
        IRecoveryObserver? observer)
    {
        JournalDatabase database = tables.Database;
        database.Begin();
        try
        {
            (Seq headSeq, Sha256Digest headHash, Epoch previous) = database.ReadHead();
            Epoch epoch = previous.Next();
            appender.Reset(headSeq, headHash, epoch);
            appender.Confirm();
            database.SetMeta(MetaKeys.Epoch, epoch.Value.ToString(CultureInfo.InvariantCulture));

            EpochState? previousState = EndPreviousEpoch(tables, previous, now, headSeq);
            tables.Epochs.InsertOpen(epoch, now, options.HostPid, options.HostVersion, headSeq.Next());

            RecoveryPlan plan = RecoveryPlanner.Plan(Snapshot(tables, epoch));
            AppendPlan(plan, appender, ids, now);
            RecoveryCounts counts = plan.Counts;
            AppendReceipt recorded = appender.Append(
                StreamId.Journal,
                expected: null,
                [
                    EventRegistry.CreateEvent(
                        EventId.New(ids),
                        new EpochOpened(epoch.Value, previous.Value, options.HostPid, options.HostVersion, previousState)),
                    EventRegistry.CreateEvent(
                        EventId.New(ids),
                        new RecoveryCompleted(
                            epoch.Value,
                            counts.OperationsVoided,
                            counts.OperationsInterrupted,
                            counts.ApprovalsVoided,
                            counts.TicketsVoided,
                            counts.SessionsSuspended)),
                ],
                now);

            // Where the next writer's tail verification starts, in the same transaction as the event (audit J2).
            database.SetMeta(MetaKeys.RecoverySeq, recorded.LastSeq.Value.ToString(CultureInfo.InvariantCulture));
            appender.WriteHead();
            observer?.BeforeCommit();
            database.Commit();
            appender.Confirm();
            return counts;
        }
        catch
        {
            database.Rollback();
            throw;
        }
    }

    /// <summary>Marks the previous epoch <c>Fenced</c> if its writer never closed it. Returns how it ended.</summary>
    private static EpochState? EndPreviousEpoch(JournalTables tables, Epoch previous, DateTimeOffset now, Seq headSeq)
    {
        if (previous.Value == 0)
        {
            return null;
        }

        EpochRow row = tables.Epochs.Find(previous)
            ?? throw new JournalException(ErrorCodes.ProjectionMismatch, $"Epoch {previous} is current but has no row.");
        if (row.State != EpochState.Open)
        {
            return row.State;
        }

        tables.Epochs.TryEnd(previous, EpochState.Fenced, now, headSeq);
        return EpochState.Fenced;
    }

    private static RecoverySnapshot Snapshot(JournalTables tables, Epoch epoch)
    {
        SessionId SessionOf(OperationId operationId) =>
            (tables.Operations.Find(operationId)
                ?? throw new JournalException(ErrorCodes.ProjectionMismatch, $"Operation {operationId} is referenced but missing.")).SessionId;

        List<ApprovalRow> pending = tables.Approvals.ListPending();
        return new RecoverySnapshot(
            epoch,
            [.. tables.Sessions.ListOpen().Select(static s => new RecoverySnapshot.Session(s.SessionId, s.State))],
            [.. tables.Operations.ListLive().Select(static o => new RecoverySnapshot.Operation(o.OperationId, o.SessionId, o.State, o.EpochCreated))],
            [.. pending.Where(static a => a.OperationId is not null).Select(a => new RecoverySnapshot.Approval(a.ApprovalId, SessionOf(a.OperationId!.Value), a.State))],
            [.. tables.Tickets.ListLive().Select(t => new RecoverySnapshot.Ticket(t.TicketId, SessionOf(t.OperationId)))])
        {
            Turns = [.. tables.Turns.ListOpen().Select(static t => new RecoverySnapshot.Turn(t.TurnId, t.SessionId))],
            Jobs = [.. tables.Jobs.ListLive().Select(static j => new RecoverySnapshot.Job(j.JobId, j.SessionId, j.Epoch))],
            Subagents = [.. tables.Subagents.ListRunning().Select(static c => new RecoverySnapshot.Child(c.SubagentId, c.ParentSessionId, c.EpochLastActive))],
            Compactions = [.. tables.Compactions.ListReserved().Select(static c => new RecoverySnapshot.Compaction(c.CompactionId, c.SessionId))],
            Reservations = [.. tables.Budget.ListReserved().Select(r => new RecoverySnapshot.Reservation(r.ReservationId, tables.Goals.Find(r.GoalId)!.SessionId, r.GoalId, r.Kind == BudgetKind.ModelRequest))],
            Goals = [.. StallRules.ListStallable(tables).Select(g => new RecoverySnapshot.StallableGoal(
                g.GoalId, g.SessionId, tables.Budget.CountUnresolved(g.GoalId), BudgetRules.Exhausted(g, tables)))],
            ControlApprovals = [.. pending.Where(static a => a.OperationId is null).Select(static a => new RecoverySnapshot.ControlApproval(
                a.ApprovalId,
                a.Stream ?? throw new JournalException(ErrorCodes.ProjectionMismatch, $"Host-control approval {a.ApprovalId} has no stream."),
                a.State))],
        };
    }

    /// <summary>Appends the plan's events, one batch per session (split when a session has more than a batch may hold).</summary>
    private static void AppendPlan(RecoveryPlan plan, EventAppender appender, IIdSource ids, DateTimeOffset now)
    {
        var batch = new List<NewEvent>();
        SessionId? current = null;
        foreach (RecoveryAction action in plan.Actions)
        {
            if (current is { } session && (session != action.SessionId || batch.Count == EventAppender.MaxEventsPerBatch))
            {
                appender.Append(StreamId.ForSession(session), expected: null, batch, now);
                batch = [];
            }

            current = action.SessionId;
            batch.Add(EventRegistry.CreateEvent(EventId.New(ids), ToEvent(action)));
        }

        if (current is { } last && batch.Count > 0)
        {
            appender.Append(StreamId.ForSession(last), expected: null, batch, now);
        }

        // A host-control approval is voided on the stream it was asked on: one batch per stream.
        foreach (IGrouping<StreamId, RecoveryPlan.ControlVoid> stream in plan.ControlVoids.GroupBy(static v => v.Stream))
        {
            foreach (RecoveryPlan.ControlVoid[] chunk in stream.Chunk(EventAppender.MaxEventsPerBatch))
            {
                appender.Append(
                    stream.Key,
                    expected: null,
                    [.. chunk.Select(v => EventRegistry.CreateEvent(EventId.New(ids), new ApprovalVoided(v.ApprovalId, VoidReason.EpochFenced)))],
                    now);
            }
        }
    }

    private static EventPayload ToEvent(RecoveryAction action) => action switch
    {
        RecoveryAction.VoidTicket ticket => new TicketVoided(ticket.TicketId, VoidReason.EpochFenced),
        RecoveryAction.VoidApproval approval => new ApprovalVoided(approval.ApprovalId, VoidReason.EpochFenced),
        RecoveryAction.VoidOperation operation => new OpVoided(operation.OperationId, VoidReason.EpochFenced),
        RecoveryAction.InterruptOperation operation => new OpInterrupted(operation.OperationId, EffectCertainty.Unknown),
        RecoveryAction.MarkJobUnknown job => new JobUnknown(job.JobId),
        RecoveryAction.MarkBudgetUnresolved reservation => new BudgetUnresolved(reservation.ReservationId),
        RecoveryAction.SettleBudget reservation => new BudgetSettled(reservation.ReservationId, 0),
        RecoveryAction.StallGoal goal => new GoalStalled(goal.GoalId, goal.UsageUnresolved ? StallReason.UsageUnresolved : StallReason.BudgetExhausted),
        RecoveryAction.SuspendSubagent child => new SubagentSuspended(child.SubagentId),
        RecoveryAction.AbandonCompaction compaction => new CompactionAbandoned(compaction.CompactionId, AbandonedByRecovery),
        RecoveryAction.EndTurn turn => new TurnEnded(turn.TurnId, TurnOutcome.Interrupted),
        RecoveryAction.SuspendSession => new SessionSuspended(SuspendReason.EpochFenced),
        _ => throw new JournalException(ErrorCodes.PreconditionViolated, "Unknown recovery action."),
    };
}
