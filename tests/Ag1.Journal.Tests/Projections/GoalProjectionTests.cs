using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// A goal's start, plans and phase moves (design spec P4.4 contracts 1 and 16, §7.3.5 goal phase; plan revision 35,
/// schema 6 D1): one goal per session, a bounded spec, every operation tagged with the goal, the read-only tier while it
/// is planned, a plan accepted only through the approval of its operation and rejected only after its denial, and only
/// the transitions of the phase machine.
/// </summary>
public sealed class GoalProjectionTests : GoalJournalTest
{
    [Fact]
    public async Task A_direct_goal_starts_executing_and_tags_every_operation_of_it()
    {
        GoalStarted started = await StartedAsync();
        DateTimeOffset now = Journal.Clock.GetUtcNow();

        Domain.Ports.AppendReceipt receipt = await Session.AppendAsync(started);
        OperationId operation = await Session.ProposeAsync();

        GoalRow goal = await GoalAsync(started.GoalId);
        Assert.Equal((GoalPhase.Executing, GoalMode.Direct, "[\"dotnet test passes\"]", now, receipt.FirstSeq), (goal.Phase, goal.Mode, goal.Criteria, goal.StartedUtc, goal.StartedSeq));
        Assert.Contains("\"verifierId\":\"dotnet.test\"", goal.Verifiers, StringComparison.Ordinal);
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal(started.GoalId, (await reader.FindActiveGoalAsync(Session.SessionId, Ct))?.GoalId);
            Assert.Equal(started.GoalId, await reader.FindOperationGoalAsync(operation, Ct));
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_plan_first_goal_is_planned_read_only_and_executes_once_the_user_approves_its_plan()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Proposed("read", tier: null));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Proposed("write", ContainmentTier.Write));
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        ApprovalId approval = await Session.AskAsync(submit);
        PlanId plan = PlanId.New(Journal.Ids);

        await Session.AppendAsync(new GoalPlanSubmitted(goal, plan, submit, await BlobAsync("the plan")));
        Assert.Equal(GoalPhase.PlanSubmitted, (await GoalAsync(goal)).Phase);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanAccepted(goal, plan));
        await Session.AppendAsync(new ApprovalGranted(approval));
        await Session.ConsumeApprovalAsync(approval, submit);
        await Session.AppendAsync(new PlanAccepted(goal, plan));

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
        Assert.Equal(PlanState.Accepted, Assert.Single(await PlansAsync(goal)).State);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanRejected(goal, plan));
        await Session.ProposeAsync(kind: "write", tier: ContainmentTier.Write);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_plan_is_rejected_only_after_the_user_denied_its_operation_and_planning_resumes()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        ApprovalId approval = await Session.AskAsync(submit);
        PlanId plan = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(goal, plan, submit, await BlobAsync("the plan")));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanRejected(goal, plan, "Too broad."));
        await Session.AppendAsync(new ApprovalDenied(approval), new OpDenied(submit, "user"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new PlanRejected(goal, plan, string.Empty));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalPlanSubmitted(goal, PlanId.New(Journal.Ids), submit, await BlobAsync("again")));
        await Session.AppendAsync(new PlanRejected(goal, plan, "Too broad."));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanRejected(goal, plan, "Again."));

        Assert.Equal(GoalPhase.Planning, (await GoalAsync(goal)).Phase);
        Assert.Equal((PlanState.Rejected, "Too broad."), (Assert.Single(await PlansAsync(goal)).State, (await PlansAsync(goal))[0].Reason));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_plan_whose_approval_expired_or_was_voided_is_rejected_too_and_planning_resumes()
    {
        // Plan revision 43, R5b: a plan that was not accepted, for whatever reason, returns the goal to planning.
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        ApprovalId approval = await Session.AskAsync(submit);
        PlanId expired = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(goal, expired, submit, await BlobAsync("the plan")));
        await Session.AppendAsync(new ApprovalExpired(approval), new OpExpired(submit));
        await Session.AppendAsync(new PlanRejected(goal, expired, "the approval expired"));
        Assert.Equal(GoalPhase.Planning, (await GoalAsync(goal)).Phase);

        OperationId again = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        PlanId voided = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(goal, voided, again, await BlobAsync("the plan, again")));
        await Session.AppendAsync(new OpVoided(again, VoidReason.PolicyChanged));
        await Session.AppendAsync(new PlanRejected(goal, voided, "the approval could no longer be used"));

        Assert.Equal(GoalPhase.Planning, (await GoalAsync(goal)).Phase);
        Assert.Equal([PlanState.Rejected, PlanState.Rejected], (await PlansAsync(goal)).Select(static plan => plan.State));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_plan_is_submitted_only_by_a_waiting_submit_plan_operation_of_the_goal_with_a_stored_plan()
    {
        OperationId before = await Session.ProposeAsync(kind: "submit_plan");
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        OperationId shell = await Session.ProposeAsync(kind: "shell", tier: ContainmentTier.ReadOnly);
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        Sha256Digest stored = await BlobAsync("the plan");

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalPlanSubmitted(goal, PlanId.New(Journal.Ids), shell, stored));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalPlanSubmitted(goal, PlanId.New(Journal.Ids), before, stored));
        await RejectedAsync(ErrorCodes.EntityNotFound, new GoalPlanSubmitted(goal, PlanId.New(Journal.Ids), submit, Sha256Digest.Compute("never stored"u8)));
        await RejectedAsync(ErrorCodes.EntityNotFound, new GoalPlanSubmitted(GoalId.New(Journal.Ids), PlanId.New(Journal.Ids), submit, stored));
        await RejectedAsync(ErrorCodes.EntityNotFound, new PlanAccepted(goal, PlanId.New(Journal.Ids)));

        // Another goal's plan answers nothing of this one.
        PlanId theirs = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(goal, theirs, submit, stored));
        await Session.AppendAsync(new GoalAbandoned(goal, "Replanned."));
        GoalId next = await StartGoalAsync(GoalMode.PlanFirst);
        await RejectedAsync(ErrorCodes.EntityNotFound, new PlanAccepted(next, theirs));
    }

    [Fact]
    public async Task A_session_pursues_one_goal_at_a_time_and_an_abandoned_goal_frees_it()
    {
        GoalId first = await StartGoalAsync();
        GoalStarted second = await StartedAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, second);
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalAbandoned(first, string.Empty));
        await Session.AppendAsync(new GoalAbandoned(first, "The user stopped it."));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalAbandoned(first, "Again."));
        await Session.AppendAsync(second);
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, second with { Objective = "Again" });

        Assert.Equal(GoalPhase.Abandoned, (await GoalAsync(first)).Phase);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_outside_the_limits_of_its_spec_is_refused()
    {
        GoalStarted good = await StartedAsync();
        GoalBudgets defaults = good.Budgets;

        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Objective = string.Empty });
        // The objective and the criteria together are at most what the goal's first prompt holds (row D-P8-119); none is empty.
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Objective = new string('x', 399_001) });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Objective = new string('x', 398_000), Criteria = [new string('c', 1_001)] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Criteria = [.. Enumerable.Repeat("c", 21)] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Criteria = [string.Empty] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Mode = GoalMode.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Budgets = defaults with { Tokens = 0 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Budgets = defaults with { WallClockMs = 0 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Budgets = defaults with { ToolCalls = -1 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Budgets = defaults with { ModelRequests = 0 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Verifiers = [Test, Test] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Verifiers = [Test with { Kind = VerifierKind.None }] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Verifiers = [Test with { VerifierId = "Dotnet.Test" }] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Verifiers = [.. Enumerable.Range(0, 33).Select(index => Test with { VerifierId = $"v{index}" })] });
        await RejectedAsync(ErrorCodes.EntityNotFound, good with { BaselineManifest = Sha256Digest.Compute("never stored"u8) });

        // There is no highest limit (row D-P8-115): past what was once the maximum, and with no limit on any budget, a goal starts.
        await Session.AppendAsync(good with { Budgets = new GoalBudgets(20_000_001, 144_000_001, GoalBudgets.NoLimitCount, 3_001), Criteria = [.. Enumerable.Repeat("c", 20)] });
        Assert.Equal(GoalBudgets.NoLimitCount, (await GoalAsync(good.GoalId)).Budgets.ToolCalls);
    }

    [Fact]
    public async Task A_long_objective_and_long_criteria_are_kept_whole_and_a_goal_of_the_old_maxima_is_kept_as_before()
    {
        // Row D-P8-119: an objective past the old 2,000 units and criteria past the old 600, up to what one goal holds, start a goal.
        GoalStarted old = await StartedAsync();
        string longest = new string('o', 399_000 - (20 * 600));
        GoalStarted large = old with { Objective = longest, Criteria = [.. Enumerable.Repeat(new string('c', 600), 20)] };
        await Session.AppendAsync(large);
        GoalRow kept = await GoalAsync(large.GoalId);
        Assert.Equal(longest, kept.Objective);
        await Session.AppendAsync(new GoalAbandoned(large.GoalId, "Next."));

        GoalStarted spec = (await StartedAsync()) with { Objective = new string('x', 50_000), Criteria = [new string('y', 2_001), "short"] };
        await Session.AppendAsync(spec);
        Assert.Equal(spec.Objective, (await GoalAsync(spec.GoalId)).Objective);
        Assert.Contains(new string('y', 2_001), (await GoalAsync(spec.GoalId)).Criteria, StringComparison.Ordinal);
        await Session.AppendAsync(new GoalAbandoned(spec.GoalId, "Next."));

        // A goal as an older build wrote it, at the old maxima, starts and is kept exactly as before: the record is the same.
        GoalStarted older = (await StartedAsync()) with { Objective = new string('a', 2_000), Criteria = [.. Enumerable.Repeat(new string('b', 600), 20)] };
        await Session.AppendAsync(older);
        GoalRow row = await GoalAsync(older.GoalId);
        Assert.Equal((older.Objective, GoalPhase.Executing), (row.Objective, row.Phase));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_moves_only_along_its_phase_machine()
    {
        GoalId planned = await StartGoalAsync(GoalMode.PlanFirst);

        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalVerifying(planned));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalExecuting(planned));
        await Session.AppendAsync(new GoalAbandoned(planned, "Replanned."));
        GoalId goal = await StartGoalAsync();
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalExecuting(goal));
        await Session.AppendAsync(new GoalVerifying(goal));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalVerifying(goal));
        await Session.AppendAsync(new GoalExecuting(goal));
        await RejectedAsync(ErrorCodes.EntityNotFound, new GoalVerifying(GoalId.New(Journal.Ids)));

        Ag1.Testing.Journals.SessionScript other = await Ag1.Testing.Journals.SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new GoalVerifying(goal)));
    }

    [Fact]
    public async Task The_goal_of_a_closed_session_does_not_change()
    {
        GoalId goal = await StartGoalAsync();
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalVerifying(goal));
        await RejectedAsync(ErrorCodes.PreconditionViolated, await StartedAsync());
    }

    private OpProposed Proposed(string kind, ContainmentTier? tier)
    {
        OperationId operation = OperationId.New(Journal.Ids);
        return new OpProposed(operation, kind, Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes("key " + operation)), Sha256Digest.Compute("action"u8), tier);
    }

    private async Task<IReadOnlyList<PlanRow>> PlansAsync(GoalId goal)
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListPlansAsync(goal, Ct);
    }
}
