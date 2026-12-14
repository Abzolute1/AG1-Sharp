using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Recovery;
using Ag1.Domain.StateMachines;

namespace Ag1.Domain.Tests.Recovery;

public sealed class RecoveryPlannerTests
{
    private static readonly Epoch Old = new(1);
    private static readonly Epoch New = new(2);
    private static readonly SessionId SessionA = new(1);
    private static readonly SessionId SessionB = new(2);

    [Fact]
    public void An_empty_journal_needs_nothing()
    {
        RecoveryPlan plan = RecoveryPlanner.Plan(new RecoverySnapshot(New, [], [], [], []));

        Assert.Empty(plan.Actions);
        Assert.Equal(default, plan.Counts);
    }

    [Fact]
    public void Operations_that_had_not_started_are_voided_and_started_ones_interrupted()
    {
        var snapshot = new RecoverySnapshot(
            New,
            Sessions: [],
            Operations:
            [
                new(new OperationId(1), SessionA, OperationState.Proposed, Old),
                new(new OperationId(2), SessionA, OperationState.AwaitingApproval, Old),
                new(new OperationId(3), SessionA, OperationState.Authorized, Old),
                new(new OperationId(4), SessionA, OperationState.Started, Old),
            ],
            Approvals: [],
            Tickets: []);

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        Assert.Equal(
            [
                new RecoveryAction.VoidOperation(SessionA, new OperationId(1)),
                new RecoveryAction.VoidOperation(SessionA, new OperationId(2)),
                new RecoveryAction.VoidOperation(SessionA, new OperationId(3)),
                new RecoveryAction.InterruptOperation(SessionA, new OperationId(4)),
            ],
            plan.Actions);
        Assert.Equal(new RecoveryCounts(3, 1, 0, 0, 0), plan.Counts);
    }

    [Fact]
    public void Terminal_operations_and_operations_of_the_new_epoch_are_left_alone()
    {
        OperationState[] terminal = [.. Enum.GetValues<OperationState>().Where(OperationMachine.IsTerminal)];
        var operations = terminal
            .Select((state, index) => new RecoverySnapshot.Operation(new OperationId((UInt128)index + 1), SessionA, state, Old))
            .Append(new RecoverySnapshot.Operation(new OperationId(100), SessionA, OperationState.Started, New))
            .ToList();

        RecoveryPlan plan = RecoveryPlanner.Plan(new RecoverySnapshot(New, [], operations, [], []));

        Assert.Empty(plan.Actions);
    }

    [Fact]
    public void Pending_approvals_unconsumed_tickets_and_active_sessions_are_made_terminal()
    {
        var snapshot = new RecoverySnapshot(
            New,
            Sessions: [new(SessionA, SessionState.Active), new(SessionB, SessionState.Suspended)],
            Operations: [],
            Approvals:
            [
                new(new ApprovalId(1), SessionA, ApprovalState.Requested),
                new(new ApprovalId(2), SessionA, ApprovalState.Granted),
                new(new ApprovalId(3), SessionA, ApprovalState.Consumed),
                new(new ApprovalId(4), SessionA, ApprovalState.Denied),
            ],
            Tickets: [new(new TicketId(1), SessionB)]);

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        Assert.Equal(
            [
                new RecoveryAction.VoidApproval(SessionA, new ApprovalId(1)),
                new RecoveryAction.VoidApproval(SessionA, new ApprovalId(2)),
                new RecoveryAction.SuspendSession(SessionA),
                new RecoveryAction.VoidTicket(SessionB, new TicketId(1)),
            ],
            plan.Actions);
        Assert.Equal(new RecoveryCounts(0, 0, 2, 1, 1), plan.Counts);
    }

    [Fact]
    public void Open_turns_are_ended_after_their_operations_and_before_their_session_is_suspended()
    {
        var snapshot = new RecoverySnapshot(
            New,
            Sessions: [new(SessionA, SessionState.Active), new(SessionB, SessionState.Suspended)],
            Operations: [new(new OperationId(1), SessionA, OperationState.Started, Old)],
            Approvals: [],
            Tickets: [])
        {
            Turns = [new(new TurnId(9), SessionB), new(new TurnId(4), SessionA)],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        Assert.Equal(
            [
                new RecoveryAction.InterruptOperation(SessionA, new OperationId(1)),
                new RecoveryAction.EndTurn(SessionA, new TurnId(4)),
                new RecoveryAction.SuspendSession(SessionA),
                new RecoveryAction.EndTurn(SessionB, new TurnId(9)),
            ],
            plan.Actions);
        Assert.Equal(new RecoveryCounts(0, 1, 0, 0, 1), plan.Counts);
        Assert.Empty(RecoveryPlanner.Plan(new RecoverySnapshot(New, [new(SessionA, SessionState.Suspended), new(SessionB, SessionState.Suspended)], [], [], [])).Actions);
    }

    [Fact]
    public void A_live_job_of_an_earlier_epoch_becomes_unknown_after_its_operation_and_before_its_turn_ends()
    {
        var snapshot = new RecoverySnapshot(
            New,
            Sessions: [new(SessionA, SessionState.Active)],
            Operations: [new(new OperationId(1), SessionA, OperationState.Started, Old)],
            Approvals: [],
            Tickets: [])
        {
            Turns = [new(new TurnId(4), SessionA)],
            Jobs = [new(new JobId(8), SessionA, Old), new(new JobId(3), SessionA, Old), new(new JobId(5), SessionA, New)],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        // The job of the new epoch is left alone; the others become unknown in id order, and nothing counts them.
        Assert.Equal(
            [
                new RecoveryAction.InterruptOperation(SessionA, new OperationId(1)),
                new RecoveryAction.MarkJobUnknown(SessionA, new JobId(3)),
                new RecoveryAction.MarkJobUnknown(SessionA, new JobId(8)),
                new RecoveryAction.EndTurn(SessionA, new TurnId(4)),
                new RecoveryAction.SuspendSession(SessionA),
            ],
            plan.Actions);
        Assert.Equal(new RecoveryCounts(0, 1, 0, 0, 1), plan.Counts);
    }

    [Fact]
    public void An_unsettled_reservation_becomes_unresolved_and_a_goal_it_stops_stalls_before_its_turn_ends()
    {
        var full = new GoalId(10);
        var spent = new GoalId(11);
        var roomy = new GoalId(12);
        var busy = new GoalId(13);
        var snapshot = new RecoverySnapshot(New, Sessions: [new(SessionA, SessionState.Active), new(SessionB, SessionState.Suspended)], [], [], [])
        {
            Turns = [new(new TurnId(4), SessionA)],
            Reservations =
            [
                new(new ReservationId(7), SessionA, full), new(new ReservationId(2), SessionA, full), new(new ReservationId(5), SessionA, roomy),
                new(new ReservationId(9), SessionB, spent), new(new ReservationId(1), SessionA, busy),
            ],
            Goals =
            [
                new(roomy, SessionA, Unresolved: 1, Exhausted: false), new(full, SessionA, Unresolved: 2, Exhausted: true),
                new(spent, SessionB, Unresolved: 0, Exhausted: true), new(busy, SessionA, Unresolved: 3, Exhausted: false),
            ],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        // Four unresolved stall a goal, and that reason wins over a limit reached; two unresolved stall nothing.
        Assert.Equal(
            [
                new RecoveryAction.MarkBudgetUnresolved(SessionA, new ReservationId(1)),
                new RecoveryAction.MarkBudgetUnresolved(SessionA, new ReservationId(2)),
                new RecoveryAction.MarkBudgetUnresolved(SessionA, new ReservationId(5)),
                new RecoveryAction.MarkBudgetUnresolved(SessionA, new ReservationId(7)),
                new RecoveryAction.StallGoal(SessionA, full, UsageUnresolved: true),
                new RecoveryAction.StallGoal(SessionA, busy, UsageUnresolved: true),
                new RecoveryAction.EndTurn(SessionA, new TurnId(4)),
                new RecoveryAction.SuspendSession(SessionA),
                new RecoveryAction.MarkBudgetUnresolved(SessionB, new ReservationId(9)),
                new RecoveryAction.StallGoal(SessionB, spent, UsageUnresolved: false),
            ],
            plan.Actions);
        Assert.Equal(new RecoveryCounts(0, 0, 0, 0, 1), plan.Counts);
    }

    /// <summary>
    /// A tool call's reservation is settled at its interruption, charged with its 0 tokens, and never counted as unresolved
    /// usage: a goal with three unresolved requests and an interrupted call does not stall (plan revisions 47 and 131, H10).
    /// </summary>
    [Fact]
    public void A_tool_calls_reservation_is_settled_and_never_stalls_its_goal_as_unresolved_usage()
    {
        var goal = new GoalId(10);
        var snapshot = new RecoverySnapshot(New, Sessions: [new(SessionA, SessionState.Suspended)], [], [], [])
        {
            Reservations = [new(new ReservationId(1), SessionA, goal, ModelRequest: false), new(new ReservationId(2), SessionA, goal, ModelRequest: false)],
            Goals = [new(goal, SessionA, Unresolved: 3, Exhausted: false)],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        Assert.Equal([new RecoveryAction.SettleBudget(SessionA, new ReservationId(1)), new RecoveryAction.SettleBudget(SessionA, new ReservationId(2))], plan.Actions);
    }

    [Fact]
    public void A_goal_that_cannot_stall_or_has_nothing_left_unresolved_is_not_stalled()
    {
        var planned = new GoalId(10);
        var exhausted = new GoalId(11);
        var snapshot = new RecoverySnapshot(New, Sessions: [new(SessionA, SessionState.Suspended)], [], [], [])
        {
            Reservations = [new(new ReservationId(1), SessionA, planned), new(new ReservationId(2), SessionA, planned), new(new ReservationId(3), SessionA, planned), new(new ReservationId(4), SessionA, planned)],
            Goals = [new(exhausted, SessionA, Unresolved: 4, Exhausted: true)],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        Assert.All(plan.Actions, static action => Assert.IsType<RecoveryAction.MarkBudgetUnresolved>(action));
        Assert.Equal(4, plan.Actions.Count);
    }

    [Fact]
    public void A_child_running_in_an_earlier_epoch_is_suspended_and_a_reserved_compaction_abandoned_before_the_turn_ends()
    {
        var snapshot = new RecoverySnapshot(New, Sessions: [new(SessionA, SessionState.Active)], [], [], [])
        {
            Turns = [new(new TurnId(4), SessionA)],
            Subagents = [new(new SubagentId(9), SessionA, Old), new(new SubagentId(3), SessionA, Old), new(new SubagentId(5), SessionA, New)],
            Compactions = [new(new CompactionId(7), SessionA)],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        // The child of the new epoch is left alone; nothing counts the others.
        Assert.Equal(
            [
                new RecoveryAction.SuspendSubagent(SessionA, new SubagentId(3)),
                new RecoveryAction.SuspendSubagent(SessionA, new SubagentId(9)),
                new RecoveryAction.AbandonCompaction(SessionA, new CompactionId(7)),
                new RecoveryAction.EndTurn(SessionA, new TurnId(4)),
                new RecoveryAction.SuspendSession(SessionA),
            ],
            plan.Actions);
        Assert.Equal(new RecoveryCounts(0, 0, 0, 0, 1), plan.Counts);
    }

    [Fact]
    public void Actions_are_grouped_by_session_in_a_fixed_order_whatever_the_input_order()
    {
        RecoverySnapshot.Operation[] operations =
        [
            new(new OperationId(9), SessionB, OperationState.Started, Old),
            new(new OperationId(5), SessionA, OperationState.Authorized, Old),
        ];
        RecoverySnapshot.Ticket[] tickets = [new(new TicketId(8), SessionB), new(new TicketId(4), SessionA)];
        RecoverySnapshot.Approval[] approvals = [new(new ApprovalId(7), SessionB, ApprovalState.Granted)];
        RecoverySnapshot.Session[] sessions = [new(SessionB, SessionState.Active), new(SessionA, SessionState.Active)];

        RecoveryPlan forward = RecoveryPlanner.Plan(new RecoverySnapshot(New, sessions, operations, approvals, tickets));
        RecoveryPlan reversed = RecoveryPlanner.Plan(new RecoverySnapshot(
            New,
            [.. sessions.Reverse()],
            [.. operations.Reverse()],
            [.. approvals.Reverse()],
            [.. tickets.Reverse()]));

        RecoveryAction[] expected =
        [
            new RecoveryAction.VoidTicket(SessionA, new TicketId(4)),
            new RecoveryAction.VoidOperation(SessionA, new OperationId(5)),
            new RecoveryAction.SuspendSession(SessionA),
            new RecoveryAction.VoidTicket(SessionB, new TicketId(8)),
            new RecoveryAction.VoidApproval(SessionB, new ApprovalId(7)),
            new RecoveryAction.InterruptOperation(SessionB, new OperationId(9)),
            new RecoveryAction.SuspendSession(SessionB),
        ];
        Assert.Equal(expected, forward.Actions);
        Assert.Equal(expected, reversed.Actions);
        Assert.All(forward.Actions, static action => Assert.True(action.SessionId == SessionA || action.SessionId == SessionB));
    }

    [Fact]
    public void A_waiting_host_control_approval_is_voided_on_its_own_stream_in_a_fixed_order()
    {
        StreamId workspace = StreamId.ForWorkspace(new WorkspaceId(7));
        RecoverySnapshot.ControlApproval[] approvals =
        [
            new(new ApprovalId(4), workspace, ApprovalState.Granted),
            new(new ApprovalId(3), StreamId.Policy, ApprovalState.Requested),
            new(new ApprovalId(2), StreamId.Policy, ApprovalState.Requested),
            new(new ApprovalId(1), StreamId.Policy, ApprovalState.Consumed),
        ];

        RecoveryPlan forward = RecoveryPlanner.Plan(new RecoverySnapshot(New, [], [], [], []) { ControlApprovals = approvals });
        RecoveryPlan reversed = RecoveryPlanner.Plan(new RecoverySnapshot(New, [], [], [], []) { ControlApprovals = [.. approvals.Reverse()] });

        RecoveryPlan.ControlVoid[] expected =
        [
            new(StreamId.Policy, new ApprovalId(2)),
            new(StreamId.Policy, new ApprovalId(3)),
            new(workspace, new ApprovalId(4)),
        ];
        Assert.Equal(expected, forward.ControlVoids);
        Assert.Equal(expected, reversed.ControlVoids);
        Assert.Empty(forward.Actions);
        Assert.Equal(3, forward.Counts.ApprovalsVoided);
    }

    /// <summary>
    /// Revision 145: an active session with nothing to make terminal was idle when its writer ended, and stays active; one beside it
    /// with work in flight is still suspended, and so is one whose only leftover is an unconsumed ticket.
    /// </summary>
    [Fact]
    public void An_idle_active_session_stays_active_and_only_a_session_with_work_in_flight_is_suspended()
    {
        var idle = new SessionId(3);
        var snapshot = new RecoverySnapshot(
            New,
            Sessions: [new(idle, SessionState.Active), new(SessionA, SessionState.Active), new(SessionB, SessionState.Active)],
            Operations: [new(new OperationId(1), idle, OperationState.Started, New)],
            Approvals: [new(new ApprovalId(1), idle, ApprovalState.Consumed)],
            Tickets: [new(new TicketId(1), SessionB)])
        {
            Turns = [new(new TurnId(4), SessionA)],
            Jobs = [new(new JobId(1), idle, New)],
            Subagents = [new(new SubagentId(1), idle, New)],
        };

        RecoveryPlan plan = RecoveryPlanner.Plan(snapshot);

        Assert.Equal(
            [
                new RecoveryAction.EndTurn(SessionA, new TurnId(4)),
                new RecoveryAction.SuspendSession(SessionA),
                new RecoveryAction.VoidTicket(SessionB, new TicketId(1)),
                new RecoveryAction.SuspendSession(SessionB),
            ],
            plan.Actions);
        Assert.Equal(2, plan.Counts.SessionsSuspended);
        Assert.Empty(RecoveryPlanner.Plan(new RecoverySnapshot(New, [new(idle, SessionState.Active)], [], [], [])).Actions);
    }

    [Fact]
    public void Recovery_is_idempotent_a_snapshot_taken_after_the_plan_yields_nothing()
    {
        var after = new RecoverySnapshot(
            New.Next(),
            Sessions: [new(SessionA, SessionState.Suspended)],
            Operations: [],
            Approvals: [],
            Tickets: []);

        Assert.Empty(RecoveryPlanner.Plan(after).Actions);
    }
}
