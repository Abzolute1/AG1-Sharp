using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;

namespace Ag1.Domain.Recovery;

/// <summary>
/// Decides what a newly opened writer must make terminal (design spec §7.4 step 4). Pure: the same snapshot
/// always yields the same plan, and a snapshot taken after the plan has been applied yields an empty plan. An active
/// session is suspended only when the plan makes something of it terminal (revision 145).
/// </summary>
public static class RecoveryPlanner
{
    /// <summary>Computes the plan for <paramref name="snapshot"/>.</summary>
    public static RecoveryPlan Plan(RecoverySnapshot snapshot)
    {
        var bySession = new SortedDictionary<UInt128, List<RecoveryAction>>();
        int operationsVoided = 0;
        int operationsInterrupted = 0;
        int approvalsVoided = 0;
        int ticketsVoided = 0;

        foreach (RecoverySnapshot.Ticket ticket in snapshot.Tickets.OrderBy(static t => t.Id.Value))
        {
            Bucket(bySession, ticket.SessionId).Add(new RecoveryAction.VoidTicket(ticket.SessionId, ticket.Id));
            ticketsVoided++;
        }

        foreach (RecoverySnapshot.Approval approval in snapshot.Approvals.OrderBy(static a => a.Id.Value))
        {
            if (approval.State is ApprovalState.Requested or ApprovalState.Granted)
            {
                Bucket(bySession, approval.SessionId).Add(new RecoveryAction.VoidApproval(approval.SessionId, approval.Id));
                approvalsVoided++;
            }
        }

        List<RecoveryPlan.ControlVoid> controlVoids = ControlVoids(snapshot);
        approvalsVoided += controlVoids.Count;
        foreach (RecoverySnapshot.Operation operation in snapshot.Operations.OrderBy(static o => o.Id.Value))
        {
            if (operation.EpochCreated >= snapshot.NewEpoch)
            {
                continue;
            }

            if (operation.State is OperationState.Proposed or OperationState.AwaitingApproval or OperationState.Authorized)
            {
                Bucket(bySession, operation.SessionId).Add(new RecoveryAction.VoidOperation(operation.SessionId, operation.Id));
                operationsVoided++;
            }
            else if (operation.State == OperationState.Started)
            {
                Bucket(bySession, operation.SessionId).Add(new RecoveryAction.InterruptOperation(operation.SessionId, operation.Id));
                operationsInterrupted++;
            }
        }

        // A job of an earlier epoch becomes unknown after its operation is interrupted; it is not counted, as an ended turn is not.
        foreach (RecoverySnapshot.Job job in snapshot.Jobs.Where(job => job.Epoch < snapshot.NewEpoch).OrderBy(static j => j.Id.Value))
        {
            Bucket(bySession, job.SessionId).Add(new RecoveryAction.MarkJobUnknown(job.SessionId, job.Id));
        }

        AddBudget(snapshot, bySession);
        AddChildrenAndCompactions(snapshot, bySession);

        // A turn ends after its operations have, and before its session is suspended.
        foreach (RecoverySnapshot.Turn turn in snapshot.Turns.OrderBy(static t => t.Id.Value))
        {
            Bucket(bySession, turn.SessionId).Add(new RecoveryAction.EndTurn(turn.SessionId, turn.Id));
        }

        int sessionsSuspended = SuspendBusySessions(snapshot, bySession);
        var actions = new List<RecoveryAction>();
        foreach (List<RecoveryAction> sessionActions in bySession.Values)
        {
            actions.AddRange(sessionActions);
        }

        return new RecoveryPlan(
            actions,
            new RecoveryCounts(operationsVoided, operationsInterrupted, approvalsVoided, ticketsVoided, sessionsSuspended))
        {
            ControlVoids = controlVoids,
        };
    }

    /// <summary>
    /// Suspends, last of its session's actions, each active session the plan makes something of terminal: it had work in flight
    /// (revision 145). An active session with nothing to recover was idle, has nothing to re-run, and stays active. Returns how many.
    /// </summary>
    private static int SuspendBusySessions(RecoverySnapshot snapshot, SortedDictionary<UInt128, List<RecoveryAction>> bySession)
    {
        int suspended = 0;
        foreach (RecoverySnapshot.Session session in snapshot.Sessions.OrderBy(static s => s.Id.Value))
        {
            if (session.State == SessionState.Active && bySession.TryGetValue(session.Id.Value, out List<RecoveryAction>? actions))
            {
                actions.Add(new RecoveryAction.SuspendSession(session.Id));
                suspended++;
            }
        }

        return suspended;
    }

    /// <summary>
    /// A reservation never settled is unresolved and charged in full; a goal that this leaves with more than three
    /// unresolved, or at a limit, stalls in the same batch. Not counted, as an ended turn is not.
    /// </summary>
    private static void AddBudget(RecoverySnapshot snapshot, SortedDictionary<UInt128, List<RecoveryAction>> bySession)
    {
        var marked = new Dictionary<UInt128, int>();
        var closed = new HashSet<UInt128>();
        foreach (RecoverySnapshot.Reservation reservation in snapshot.Reservations.OrderBy(static r => r.Id.Value))
        {
            closed.Add(reservation.GoalId.Value);
            if (!reservation.ModelRequest)
            {
                // A tool call is settled at its outcome, the interruption, and charged; it has no usage to be unknown.
                Bucket(bySession, reservation.SessionId).Add(new RecoveryAction.SettleBudget(reservation.SessionId, reservation.Id));
                continue;
            }

            Bucket(bySession, reservation.SessionId).Add(new RecoveryAction.MarkBudgetUnresolved(reservation.SessionId, reservation.Id));
            marked[reservation.GoalId.Value] = marked.GetValueOrDefault(reservation.GoalId.Value) + 1;
        }

        foreach (RecoverySnapshot.StallableGoal goal in snapshot.Goals.OrderBy(static g => g.Id.Value))
        {
            int count = marked.GetValueOrDefault(goal.Id.Value);
            if (closed.Contains(goal.Id.Value) && (goal.Unresolved + count > BudgetArithmetic.MaxUnresolved || goal.Exhausted))
            {
                Bucket(bySession, goal.SessionId).Add(new RecoveryAction.StallGoal(goal.SessionId, goal.Id, goal.Unresolved + count > BudgetArithmetic.MaxUnresolved));
            }
        }
    }

    /// <summary>
    /// A child running in an earlier epoch is suspended, and a compaction left reserved is abandoned, before the turn
    /// ends. Neither is counted, as an ended turn is not.
    /// </summary>
    private static void AddChildrenAndCompactions(RecoverySnapshot snapshot, SortedDictionary<UInt128, List<RecoveryAction>> bySession)
    {
        foreach (RecoverySnapshot.Child child in snapshot.Subagents.Where(child => child.Epoch < snapshot.NewEpoch).OrderBy(static c => c.Id.Value))
        {
            Bucket(bySession, child.ParentSessionId).Add(new RecoveryAction.SuspendSubagent(child.ParentSessionId, child.Id));
        }

        foreach (RecoverySnapshot.Compaction compaction in snapshot.Compactions.OrderBy(static c => c.Id.Value))
        {
            Bucket(bySession, compaction.SessionId).Add(new RecoveryAction.AbandonCompaction(compaction.SessionId, compaction.Id));
        }
    }

    /// <summary>Every requested or granted host-control approval, by stream and then by id: each is voided on its own stream.</summary>
    private static List<RecoveryPlan.ControlVoid> ControlVoids(RecoverySnapshot snapshot) =>
    [
        .. snapshot.ControlApprovals
            .Where(static a => a.State is ApprovalState.Requested or ApprovalState.Granted)
            .OrderBy(static a => a.Stream.Value, StringComparer.Ordinal)
            .ThenBy(static a => a.Id.Value)
            .Select(static a => new RecoveryPlan.ControlVoid(a.Stream, a.Id)),
    ];

    private static List<RecoveryAction> Bucket(SortedDictionary<UInt128, List<RecoveryAction>> bySession, SessionId sessionId)
    {
        if (!bySession.TryGetValue(sessionId.Value, out List<RecoveryAction>? actions))
        {
            actions = [];
            bySession.Add(sessionId.Value, actions);
        }

        return actions;
    }
}
