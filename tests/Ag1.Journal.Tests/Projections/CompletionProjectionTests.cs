using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The completion transaction in the journal, design spec P4.4 contract 10 (plan revision 35, schema 6 D1 and
/// D11): the journal makes checks 1 to 5 against its tables when it applies an outcome. A goal completes only by a
/// started <c>complete</c> operation, with nothing of it running, every cited receipt a passed receipt of the goal,
/// every pinned verifier met, and no drift; a review names exactly what the checks find; a rejection only a reason
/// that holds. No route around a check is left open.
/// </summary>
public sealed class CompletionProjectionTests : GoalJournalTest
{
    [Fact]
    public async Task A_goal_with_every_verifier_met_and_no_drift_completes_and_frees_its_session()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await Session.AppendAsync(new GoalCompleted(goal, Revision, [test, build], Config, []));

        Assert.Equal(GoalPhase.Completed, (await GoalAsync(goal)).Phase);
        await using (JournalReader reader = Journal.OpenReader())
        {
            Assert.Null(await reader.FindActiveGoalAsync(Session.SessionId, Ct));
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_transaction_is_begun_only_by_a_started_complete_operation_of_the_goal_while_it_verifies()
    {
        OperationId untagged = await Session.StartNewOperationAsync("complete");
        GoalId goal = await StartGoalAsync();
        OperationId shell = await Session.StartNewOperationAsync("shell");
        OperationId proposed = await Session.ProposeAsync(kind: "complete");
        OperationId complete = await Session.StartNewOperationAsync("complete");

        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalCommitting(goal, complete));
        await Session.AppendAsync(new GoalVerifying(goal));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitting(goal, shell));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitting(goal, proposed));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitting(goal, untagged));
        await Session.AppendAsync(new GoalCommitting(goal, complete));
    }

    [Fact]
    public async Task An_outcome_applies_only_to_a_goal_in_the_completion_transaction()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await Session.StartNewOperationAsync("shell");

        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalCompleted(goal, Revision, [test, build], Config, []));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test, build], OtherRevision, []));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        await RejectedAsync(ErrorCodes.EntityNotFound, new GoalCompleted(GoalId.New(Journal.Ids), Revision, [test, build], Config, []));
    }

    [Fact]
    public async Task An_operation_of_the_goal_that_has_not_ended_rejects_the_commit()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        OperationId running = await Session.StartNewOperationAsync("shell");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test, build], OtherRevision, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitRejected(goal, CommitRejection.EvidenceMissing));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.OperationsPending));

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
        await Session.SucceedAsync(running);
    }

    [Fact]
    public async Task A_second_complete_operation_that_has_not_started_is_pending_too()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await Session.ProposeAsync(kind: "complete");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.OperationsPending));
    }

    [Fact]
    public async Task Missing_or_foreign_or_failed_evidence_rejects_the_commit()
    {
        GoalId other = await StartGoalAsync();
        VerificationId foreign = await ReceiptAsync(other, "dotnet.test");
        await Session.AppendAsync(new GoalAbandoned(other, "Another goal."));
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        VerificationId failed = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed);
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build, VerificationId.New(Journal.Ids)], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build, foreign], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build, failed], Config, []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalCompleted(goal, Revision, [test, build, test], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitRejected(goal, CommitRejection.OperationsPending));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.EvidenceMissing));
    }

    [Fact]
    public async Task A_pinned_verifier_without_a_cited_passed_receipt_rejects_the_commit()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test], OtherRevision, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
    }

    [Theory]
    [InlineData(VerificationStatus.Failed, true)]
    [InlineData(VerificationStatus.Failed, false)]
    [InlineData(VerificationStatus.TimedOut, true)]
    [InlineData(VerificationStatus.TimedOut, false)]
    [InlineData(VerificationStatus.NoTests, true)]
    [InlineData(VerificationStatus.NoTests, false)]
    [InlineData(VerificationStatus.Inconclusive, true)]
    [InlineData(VerificationStatus.Inconclusive, false)]
    [InlineData(VerificationStatus.Passed, true)]
    [InlineData(VerificationStatus.Passed, false)]
    public async Task An_earlier_pass_cannot_hide_the_latest_result_of_a_pinned_check(VerificationStatus latest, bool mandatory)
    {
        GoalStarted started = await StartedAsync();
        await Session.AppendAsync(mandatory ? started with { Requirements = [new GoalRequirement("must-pass", "The suite must pass.", "dotnet.test")] } : started);
        GoalId goal = started.GoalId;
        VerificationId passed = await ReceiptAsync(goal, "dotnet.test");
        VerificationId current = await ReceiptAsync(goal, "dotnet.test", latest);
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [passed, build], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [passed, build], OtherRevision, []));
        if (latest == VerificationStatus.Passed)
        {
            // Even two green runs can differ in the tests they ran. Only the latest one counts.
            await Session.AppendAsync(new GoalCompleted(goal, Revision, [current, build], Config, []));
        }
        else
        {
            await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Drift_of_the_verifier_configuration_is_left_for_review_and_named_exactly()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test", config: OtherRevision);
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test, build], Revision, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.VerifierConfigDrift, ReviewReason.SourceDrift], [test, build], Revision, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.VerifierConfigDrift, ReviewReason.VerifierConfigDrift], [test, build], Revision, []));
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.VerifierConfigDrift], [test, build], Revision, [], await BlobAsync("the model's summary")));

        Assert.Equal(GoalPhase.ReviewRequired, (await GoalAsync(goal)).Phase);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalAbandoned(goal, "The model gives up."));
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sources_that_changed_after_a_receipt_or_during_it_are_left_for_review(bool duringTheRun)
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = duringTheRun ? await ReceiptAsync(goal, "dotnet.test", before: OtherRevision) : await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);
        var now = duringTheRun ? Revision : OtherRevision;

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, now, [test, build], Config, []));
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test, build], now, []));
    }

    [Fact]
    public async Task A_goal_that_pinned_no_verifier_can_only_be_left_for_review()
    {
        GoalId goal = await StartGoalAsync(verifiers: []);
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [], Config, []));
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.NoVerifier], [], Revision, []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_protected_path_needs_review_unless_the_goal_allows_test_changes(bool allowed)
    {
        GoalId goal = await StartGoalAsync(allowTestChanges: allowed);
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);
        var review = new GoalReviewRequired(goal, [ReviewReason.VerifierInputsModified], [test, build], Revision, ["tests/a_test.cs"]);

        if (allowed)
        {
            await RejectedAsync(ErrorCodes.PreconditionViolated, review);
            await Session.AppendAsync(new GoalCompleted(goal, Revision, [test, build], Config, []));
        }
        else
        {
            await RejectedAsync(ErrorCodes.PayloadInvalid, review with { ChangedPaths = ["tests/a_test.cs", "tests/a_test.cs"] });
            await RejectedAsync(ErrorCodes.PayloadInvalid, review with { ChangedPaths = [string.Empty] });
            await Session.AppendAsync(review);
        }
    }

    [Fact]
    public async Task A_completion_names_the_pinned_configuration_and_only_real_baseline_failures()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId baselineFailed = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true);
        VerificationId baselinePassed = await ReceiptAsync(goal, "dotnet.build", baseline: true);
        // A non-baseline failure followed by a fresh pass isolates the baseline list checks below.
        VerificationId failedLater = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed);
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalCompleted(goal, Revision, [test, build], Config, [failedLater]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalCompleted(goal, Revision, [test, build], OtherRevision, []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalCompleted(goal, Revision, [test, build], Config, [baselinePassed]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalCompleted(goal, Revision, [test, build], Config, [test]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalCompleted(goal, Revision, [test, build], Config, [baselineFailed, baselineFailed]));
        await Session.AppendAsync(new GoalCompleted(goal, Revision, [test, build], Config, [baselineFailed]));
    }

    [Fact]
    public async Task No_receipt_is_a_baseline_once_a_write_of_the_goal_has_started()
    {
        GoalId goal = await StartGoalAsync();
        await ReceiptAsync(goal, "dotnet.test", baseline: true);
        OperationId write = await Session.StartNewOperationAsync("write");
        await Session.SucceedAsync(write);

        await Assert.ThrowsAnyAsync<Ag1Exception>(() => ReceiptAsync(goal, "dotnet.test", baseline: true));
        await ReceiptAsync(goal, "dotnet.test");
    }

    [Theory]
    [InlineData("shell")]
    [InlineData("job")]
    [InlineData("task")]
    [InlineData("mcp_call")]
    [InlineData("undo.restore")]
    public async Task No_receipt_is_a_baseline_once_any_operation_of_the_goal_that_can_change_the_workspace_has_started(string kind)
    {
        // Audit of 2026-12-02, G3: before it only a write or an edit ended the baseline, and a test broken through the
        // shell was forgiven as a baseline failure.
        GoalId goal = await StartGoalAsync();
        await ReceiptAsync(goal, "dotnet.test", baseline: true);
        OperationId change = await Session.StartNewOperationAsync(kind);
        await Session.SucceedAsync(change);

        await Assert.ThrowsAnyAsync<Ag1Exception>(() => ReceiptAsync(goal, "dotnet.test", baseline: true));
        await ReceiptAsync(goal, "dotnet.test");
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_receipt_that_ran_on_another_revision_than_the_goal_started_from_is_no_baseline()
    {
        // No operation of the goal changed anything, yet the files did: by any route, the run is not of the start.
        GoalId goal = await StartGoalAsync();

        await Assert.ThrowsAnyAsync<Ag1Exception>(() => ReceiptAsync(goal, "dotnet.test", before: OtherRevision, after: OtherRevision, baseline: true));
        await ReceiptAsync(goal, "dotnet.test", baseline: true);
    }

    [Fact]
    public async Task A_background_job_of_the_goal_that_still_runs_holds_the_commit_back()
    {
        // Audit of 2026-12-02, G12: a running job keeps changing the files the commit judges.
        GoalId goal = await StartGoalAsync();
        OperationId start = await Session.StartNewOperationAsync("job");
        var job = JobId.New(Journal.Ids);
        await Session.AppendAsync(new JobIntent(job, start, Domain.Primitives.Sha256Digest.Compute("command"u8)));
        await Session.AppendAsync(new JobRunning(job, 4242));
        await Session.SucceedAsync(start);
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.OperationsPending));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_review_may_name_the_configuration_drift_the_host_detected_at_the_commit_and_nothing_else_beyond_its_checks()
    {
        // Audit of 2026-12-02, G1: the Host detects the configuration again at the commit; what it finds needs the files.
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.SourceDrift], [test, build], Revision, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalReviewRequired(goal, [ReviewReason.VerifierConfigDrift, ReviewReason.NoVerifier], [test, build], Revision, []));
        await Session.AppendAsync(new GoalReviewRequired(goal, [ReviewReason.VerifierConfigDrift], [test, build], Revision, []));

        Assert.Equal(GoalPhase.ReviewRequired, (await GoalAsync(goal)).Phase);
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_review_may_name_fewer_tests_than_the_baseline_as_modified_inputs_only_while_tests_may_not_change(bool allowed)
    {
        // Audit of 2026-12-02, G2: the Host compares the test totals with the baseline's; the journal cannot read outputs.
        GoalId goal = await StartGoalAsync(allowTestChanges: allowed);
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);
        var review = new GoalReviewRequired(goal, [ReviewReason.VerifierInputsModified], [test, build], Revision, []);

        if (allowed)
        {
            await RejectedAsync(ErrorCodes.PreconditionViolated, review);
        }
        else
        {
            await Session.AppendAsync(review);
            JournalAssert.Valid(Journal);
        }
    }

    [Fact]
    public async Task No_outcome_is_applied_once_the_session_is_closed()
    {
        GoalId goal = await StartGoalAsync();
        VerificationId test = await ReceiptAsync(goal, "dotnet.test");
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);
        await Session.AppendAsync(new Contracts.Events.SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
    }

    [Fact]
    public async Task A_rejection_names_a_reason()
    {
        GoalId goal = await StartGoalAsync();
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCommitRejected(goal, CommitRejection.None));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
    }
}
