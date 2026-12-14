using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The strength receipt and the rigorous goal in the journal (2026-12-10, schema 15): a strength receipt, and no other, carries well formed
/// results, kept in its row; it is passed only with the bar met; a rigorous goal that pins one completes only on a passed one, by the
/// completion rules every pinned verifier already has; only a rigorous goal pins a strength check. A version 14 journal is upgraded with
/// its receipts unchanged.
/// </summary>
public sealed class StrengthProjectionTests : GoalJournalTest
{
    private static readonly PinnedVerifier NodeTest = new("node.test", "node", VerifierKind.Test, Sha256Digest.Compute("node test"u8));
    private static readonly PinnedVerifier NodeStrength = new("node.strength", "node", VerifierKind.Strength, Sha256Digest.Compute("node strength"u8));
    private static readonly StrengthResults Strong = new(19, 20, 31, [new StrengthSurvivor("src/a.js", 4, "return a + b;", "return a - b;")]);
    private static readonly StrengthResults Weak = new(10, 20, 31, [.. Enumerable.Range(1, 10).Select(static line => new StrengthSurvivor("src/a.js", line, "x < y", "x >= y"))]);

    [Fact]
    public async Task A_rigorous_goal_completes_on_a_passed_strength_receipt_whose_results_its_row_keeps()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await StrengthReceiptAsync(goal, NodeTest.VerifierId, VerifierKind.Test, VerificationStatus.Passed, null);
        VerificationId strength = await StrengthReceiptAsync(goal, NodeStrength.VerifierId, VerifierKind.Strength, VerificationStatus.Passed, Strong);
        await CommittingAsync(goal);

        await Session.AppendAsync(new GoalCompleted(goal, Revision, [test, strength], Config, []));

        Assert.Equal(GoalPhase.Completed, (await GoalAsync(goal)).Phase);
        await using (JournalReader reader = Journal.OpenReader())
        {
            ReceiptRow row = Assert.Single(await reader.ListReceiptsAsync(Session.SessionId, Ct), candidate => candidate.ReceiptId == strength);
            Assert.Equal((VerifierKind.Strength, Strong), (row.Kind, row.Strength));
        }

        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_rigorous_goal_cannot_complete_with_only_a_failed_strength_receipt_or_none()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await StrengthReceiptAsync(goal, NodeTest.VerifierId, VerifierKind.Test, VerificationStatus.Passed, null);
        VerificationId failed = await StrengthReceiptAsync(goal, NodeStrength.VerifierId, VerifierKind.Strength, VerificationStatus.Failed, Weak);
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test], Config, []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, failed], Config, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));

        Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
    }

    [Theory]
    [InlineData("a strength receipt without results")]
    [InlineData("a test receipt with strength results")]
    [InlineData("a passed strength receipt below the bar")]
    [InlineData("a passed strength receipt of fewer than twenty changes with more sites")]
    [InlineData("survivors that do not match the count")]
    [InlineData("survivors out of order")]
    [InlineData("a survivor whose line is unchanged")]
    public async Task A_strength_receipt_that_is_not_well_formed_is_refused(string variant)
    {
        GoalId goal = await StartRigorousAsync();
        (VerifierKind kind, VerificationStatus status, StrengthResults? results) = variant switch
        {
            "a strength receipt without results" => (VerifierKind.Strength, VerificationStatus.Failed, (StrengthResults?)null),
            "a test receipt with strength results" => (VerifierKind.Test, VerificationStatus.Passed, Strong),
            "a passed strength receipt below the bar" => (VerifierKind.Strength, VerificationStatus.Passed, Weak),
            "a passed strength receipt of fewer than twenty changes with more sites" => (VerifierKind.Strength, VerificationStatus.Passed, new StrengthResults(10, 10, 31, [])),
            "survivors that do not match the count" => (VerifierKind.Strength, VerificationStatus.Failed, Strong with { Caught = 18 }),
            "survivors out of order" => (VerifierKind.Strength, VerificationStatus.Failed, new StrengthResults(18, 20, 31, [new StrengthSurvivor("src/b.js", 1, "a", "b"), new StrengthSurvivor("src/a.js", 1, "a", "b")])),
            _ => (VerifierKind.Strength, VerificationStatus.Failed, new StrengthResults(19, 20, 31, [new StrengthSurvivor("src/a.js", 1, "same", "same")])),
        };
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");

        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpSucceeded(check, Text, EffectCertainty.Committed), Recorded(goal, check, output, NodeStrength.VerifierId, kind, status, results));
    }

    [Fact]
    public async Task A_project_with_fewer_sites_than_twenty_passes_when_every_site_is_measured()
    {
        GoalId goal = await StartRigorousAsync();

        VerificationId small = await StrengthReceiptAsync(goal, NodeStrength.VerifierId, VerifierKind.Strength, VerificationStatus.Passed, new StrengthResults(9, 9, 9, []));

        await using JournalReader reader = Journal.OpenReader();
        Assert.Equal(VerificationStatus.Passed, Assert.Single(await reader.ListReceiptsAsync(Session.SessionId, Ct), row => row.ReceiptId == small).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task Only_a_rigorous_goal_pins_a_strength_check_and_false_is_never_written(bool? rigorous)
    {
        GoalStarted started = await StartedAsync(verifiers: [NodeTest, NodeStrength]);

        await RejectedAsync(ErrorCodes.PayloadInvalid, started with { Rigorous = rigorous });
    }

    [Fact]
    public async Task A_version_14_journal_is_upgraded_with_its_receipts_unchanged_and_then_takes_strength_receipts()
    {
        GoalId goal = await StartRigorousAsync();
        VerificationId test = await StrengthReceiptAsync(goal, NodeTest.VerifierId, VerifierKind.Test, VerificationStatus.Failed, null, new TestResults(3, 0, ["A"]));
        await Writer.DisposeAsync();
        string before;
        using (var tamper = new Tamper(Journal))
        {
            tamper.DowngradeToVersionFourteen();
            before = tamper.TableSql("verification_receipts");
            Assert.DoesNotContain("strength", before, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, Journal.Verify().FailureCode);
        await ReopenAsync();
        Assert.True(Journal.Verify().IsValid, Journal.Verify().Detail);
        VerificationId strength = await StrengthReceiptAsync(goal, NodeStrength.VerifierId, VerifierKind.Strength, VerificationStatus.Passed, Strong);

        await using (JournalReader reader = Journal.OpenReader())
        {
            IReadOnlyList<ReceiptRow> rows = await reader.ListReceiptsAsync(Session.SessionId, Ct);
            Assert.Equal((VerifierKind.Test, new TestResults(3, 0, ["A"]), (StrengthResults?)null), rows.Single(row => row.ReceiptId == test) is var old ? (old.Kind, old.Results, old.Strength) : default);
            Assert.Equal(Strong, rows.Single(row => row.ReceiptId == strength).Strength);
        }

        using (var tamper = new Tamper(Journal))
        {
            Assert.Contains("'Strength'", tamper.TableSql("verification_receipts"), StringComparison.Ordinal);
        }

        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    private async Task<GoalId> StartRigorousAsync()
    {
        GoalStarted started = await StartedAsync(verifiers: [NodeTest, NodeStrength]) with { Rigorous = true };
        await Session.AppendAsync(started);
        return started.GoalId;
    }

    private async Task<VerificationId> StrengthReceiptAsync(GoalId goal, string verifier, VerifierKind kind, VerificationStatus status, StrengthResults? strength, TestResults? results = null)
    {
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");
        VerificationRecorded recorded = Recorded(goal, check, output, verifier, kind, status, strength) with { Results = results };
        await Session.AppendAsync(new OpSucceeded(check, Text, EffectCertainty.Committed), recorded);
        return recorded.ReceiptId;
    }

    private VerificationRecorded Recorded(GoalId goal, OperationId check, ArtifactId output, string verifier, VerifierKind kind, VerificationStatus status, StrengthResults? strength) =>
        new(
            VerificationId.New(Journal.Ids), check, verifier, kind, Config, Sha256Digest.Compute("argv"u8), status == VerificationStatus.Passed ? 0 : 1, status,
            Revision, Revision, output, Baseline: false, [], goal, Results: null, Strength: strength);
}
