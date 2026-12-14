using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 16 (2026-12-10): a plan is drafted only while its goal is planned; an accepted plan is revised with a reason
/// at the next version only while its goal works; a step's check names a shell operation of the goal; a plan is accepted by rule only
/// for a goal whose owner chose that at its start; a goal's specification files are kept with its start; and a version 15 journal is
/// upgraded by the next writer with nothing of it changed.
/// </summary>
public sealed class SchemaSixteenTests : GoalJournalTest
{
    private const string Draft = """{"decisions":[],"steps":[{"id":"S1","text":"Write it"}]}""";

    [Fact]
    public async Task A_draft_is_taken_only_while_planned_and_a_revision_only_at_the_next_version_with_a_reason()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        await Session.AppendAsync(new PlanDrafted(goal, Draft));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new PlanDrafted(goal, "not json"));
        PlanId plan = await AcceptedAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanDrafted(goal, Draft));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanRevised(goal, plan, 3, Draft, "Skipped a version."));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new PlanRevised(goal, plan, 2, Draft, string.Empty));
        await Session.AppendAsync(new PlanRevised(goal, plan, 2, Draft, "S1 is split in two."));
        await Session.AppendAsync(new PlanRevised(goal, plan, 3, Draft, "The store needs a lock."));

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_steps_check_names_a_shell_operation_of_the_goal_and_its_products_digests()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        PlanId plan = await AcceptedAsync(goal);
        OperationId shell = await Session.StartNewOperationAsync("shell", ContainmentTier.Write);
        OperationId read = await Session.StartNewOperationAsync("read", ContainmentTier.ReadOnly);

        await Session.AppendAsync(new PlanStepChecked(goal, plan, "S1", shell, Passed: true, [new StepProduct("src/a.js", new string('b', 64)), new StepProduct("src/b.js", null)]));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanStepChecked(goal, plan, "S1", read, Passed: true, []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new PlanStepChecked(goal, plan, "S1", shell, Passed: true, [new StepProduct("src/a.js", "not a digest")]));

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_plan_is_accepted_by_rule_only_for_a_goal_started_so_and_once_the_policy_authorized_its_operation()
    {
        GoalStarted byRule = await StartedAsync(GoalMode.PlanFirst) with { PlanByRule = true, Specs = [new GoalSpecFile("SPEC.md", new string('a', 64), 2568)] };
        await RejectedAsync(ErrorCodes.PayloadInvalid, byRule with { Mode = GoalMode.Direct });
        await Session.AppendAsync(byRule);
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        PlanId plan = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(byRule.GoalId, plan, submit, await BlobAsync("the plan")));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanAccepted(byRule.GoalId, plan, ByRule: true));

        await Session.AuthorizeByPolicyAsync(submit);
        await Session.AppendAsync(new PlanAccepted(byRule.GoalId, plan, ByRule: true));

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(byRule.GoalId)).Phase);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_the_owner_answers_cannot_have_its_plan_accepted_by_rule()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        PlanId plan = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(goal, plan, submit, await BlobAsync("the plan")));
        await Session.AuthorizeByPolicyAsync(submit);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new PlanAccepted(goal, plan, ByRule: true));
    }

    [Fact]
    public async Task A_version_15_journal_is_upgraded_by_the_next_writer_and_reads_as_it_did()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        PlanId plan = await AcceptedAsync(goal);
        await Writer.DisposeAsync();
        using (var tamper = new Tamper(Journal))
        {
            tamper.DowngradeToVersionFifteen();
            Assert.False(tamper.HasTable("plan_revisions"));
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, Journal.Verify().FailureCode);
        await ReopenAsync();
        Assert.True(Journal.Verify().IsValid, Journal.Verify().Detail);
        await Session.AppendAsync(new SessionResumed());

        await Session.AppendAsync(new PlanRevised(goal, plan, 2, Draft, "Revised after the upgrade."));
        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    /// <summary>The goal's plan, submitted and accepted by the owner's approval.</summary>
    private async Task<PlanId> AcceptedAsync(GoalId goal)
    {
        OperationId submit = await Session.ProposeAsync(kind: "submit_plan", tier: ContainmentTier.ReadOnly);
        ApprovalId approval = await Session.AskAsync(submit);
        PlanId plan = PlanId.New(Journal.Ids);
        await Session.AppendAsync(new GoalPlanSubmitted(goal, plan, submit, await BlobAsync("the plan " + plan)));
        await Session.AppendAsync(new ApprovalGranted(approval));
        await Session.ConsumeApprovalAsync(approval, submit);
        await Session.AppendAsync(new PlanAccepted(goal, plan));
        return plan;
    }
}
