using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 13 (the owner, 2026-12-05, row D-P8-115): a version 12 journal is upgraded by the next writer with its events
/// and tables unchanged, and a goal that ran out of budget under it reads as paused at its limit, which the owner resumes under new
/// limits, its spend kept.
/// </summary>
public sealed class SchemaThirteenMigrationTests : GoalJournalTest
{
    [Fact]
    public async Task A_version_12_journals_goal_that_ran_out_of_budget_is_paused_at_its_limit_after_the_upgrade_and_resumes_under_new_limits()
    {
        GoalStarted started = await StartedAsync() with { Budgets = Defaults with { ToolCalls = 2 } };
        await Session.AppendAsync(started);
        GoalId goal = started.GoalId;
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved first = new(ReservationId.New(Journal.Ids), goal, BudgetClass.Normal, BudgetKind.ToolCall, 0, OperationId: operation);
        BudgetReserved last = new(ReservationId.New(Journal.Ids), goal, BudgetClass.Verification, BudgetKind.ToolCall, 0, OperationId: operation);
        await Session.AppendAsync(first, last);
        await Session.AppendAsync(new BudgetSettled(first.ReservationId, 0), new BudgetSettled(last.ReservationId, 0), new GoalStalled(goal, StallReason.BudgetExhausted));
        await Writer.DisposeAsync();
        using (var tamper = new Tamper(Journal))
        {
            tamper.DowngradeToVersionTwelve();
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, Journal.Verify().FailureCode);
        await ReopenAsync();
        Assert.True(Journal.Verify().IsValid, Journal.Verify().Detail);
        await Session.AppendAsync(new SessionResumed());

        // The goal waits at its limit, as the tracker and the session list say: paused, not ended.
        GoalRow paused = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Stalled, (StallReason?)StallReason.BudgetExhausted), (paused.Phase, paused.StallReason));
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.True(Assert.Single(await reader.ListSessionSummariesAsync(Ct), row => row.SessionId == Session.SessionId) is { GoalPaused: true, GoalAtLimit: true });
        }

        GoalBudgets more = Defaults with { ToolCalls = 4 };
        Sha256Digest digest = OwnerDecisionDigest.Resume(goal, nameof(StallReason.BudgetExhausted), (more.Tokens, more.WallClockMs, more.ToolCalls, more.ModelRequests));
        var approval = ApprovalId.New(Journal.Ids);
        await Session.AppendAsync(new ApprovalControlRequested(approval, ApprovalSubjects.GoalResume, digest, PolicyDocument.Default.Revision), new ApprovalGranted(approval));
        await Session.AppendAsync(new ApprovalControlConsumed(approval, digest), new GoalResumed(goal, more));

        GoalRow resumed = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Executing, more), (resumed.Phase, resumed.Budgets));
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Equal([BudgetState.Settled, BudgetState.Settled], (await reader.ListBudgetAsync(goal, Ct)).Select(static row => row.State));
        }

        JournalAssert.Valid(Journal);
    }
}
