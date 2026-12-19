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
/// Baseline subtraction in the journal (design spec AC-4.13; plan revision 60, design notes
/// B2, B4, B5): a receipt's results are a failed test run's and well formed, kept in its row; a failed receipt may be
/// cited only when the goal's first baseline receipt of its verifier, failed with results, has the same counts and names
/// every test it names. The journal makes the check itself, so nothing the Kernel claims passes without it.
/// </summary>
public sealed class SubtractionProjectionTests : GoalJournalTest
{
    private static readonly TestResults OneOfThree = new(3, 0, ["A"]);

    [Fact]
    public async Task A_failed_receipt_its_baseline_subtracts_can_be_cited_and_completes_the_goal()
    {
        GoalId goal = await StartGoalAsync();
        await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true, results: new TestResults(3, 0, ["A", "B"]));
        VerificationId test = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, results: OneOfThree);
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await Session.AppendAsync(new GoalCompleted(goal, Revision, [test, build], Config, [await BaselineAsync(goal)]));

        Assert.Equal(GoalPhase.Completed, (await GoalAsync(goal)).Phase);
        await using (JournalReader reader = Journal.OpenReader())
        {
            ReceiptRow row = Assert.Single(await reader.ListReceiptsAsync(Session.SessionId, Ct), candidate => candidate.ReceiptId == test);
            Assert.Equal(OneOfThree, row.Results);
        }

        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData("dotnet.test", false)]
    [InlineData("dotnet.test", true)]
    [InlineData("dotnet.build", false)]
    [InlineData("dotnet.build", true)]
    public async Task Baseline_subtraction_cannot_replace_the_pass_required_for_a_specific_verifier(string required, bool retry)
    {
        GoalStarted started = await StartedAsync();
        await Session.AppendAsync(started with { Requirements = [new GoalRequirement("must-pass", "A passing run is mandatory.", required)] });
        GoalId goal = started.GoalId;
        VerificationId baseline = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true, results: OneOfThree);
        VerificationId failed = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, results: OneOfThree);
        VerificationId? passed = retry ? await ReceiptAsync(goal, "dotnet.test") : null;
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        var subtracted = new GoalCompleted(goal, Revision, [failed, build], Config, [baseline]);
        if (passed is { } latest)
        {
            // A writer must cite the passing retry when it exists.
            await RejectedAsync(ErrorCodes.PreconditionViolated, subtracted);
            await Session.AppendAsync(new GoalCompleted(goal, Revision, [latest, build], Config, [baseline]));
        }
        else if (string.Equals(required, "dotnet.test", StringComparison.Ordinal))
        {
            await RejectedAsync(ErrorCodes.PreconditionViolated, subtracted);
            await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.VerifierUnmet));
            Assert.Equal(GoalPhase.Executing, (await GoalAsync(goal)).Phase);
            JournalAssert.Valid(Journal);
            return;
        }
        else
        {
            // Only the build requires a pass. The unrelated test retains its ordinary baseline rule.
            await Session.AppendAsync(subtracted);
        }

        Assert.Equal(GoalPhase.Completed, (await GoalAsync(goal)).Phase);
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData("a test failing that did not at baseline")]
    [InlineData("a different total")]
    [InlineData("a different skipped count")]
    [InlineData("a baseline that passed")]
    [InlineData("a baseline without results")]
    [InlineData("a receipt without results")]
    [InlineData("a baseline of another verifier only")]
    [InlineData("no baseline at all")]
    public async Task A_failed_receipt_its_baseline_does_not_subtract_cannot_be_cited(string variant)
    {
        GoalId goal = await StartGoalAsync();
        TestResults after = variant switch
        {
            "a test failing that did not at baseline" => new TestResults(3, 0, ["A", "B"]),
            "a different total" => new TestResults(4, 0, ["A"]),
            "a different skipped count" => new TestResults(3, 1, ["A"]),
            _ => OneOfThree,
        };
        switch (variant)
        {
            case "a baseline that passed":
                await ReceiptAsync(goal, "dotnet.test", baseline: true);
                break;
            case "a baseline without results":
                await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true);
                break;
            case "a baseline of another verifier only":
                await ReceiptAsync(goal, "node.test", VerificationStatus.Failed, baseline: true, results: OneOfThree);
                break;
            case "no baseline at all":
                break;
            default:
                await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true, results: OneOfThree);
                break;
        }

        VerificationId test = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, results: string.Equals(variant, "a receipt without results", StringComparison.Ordinal) ? null : after);
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
        await Session.AppendAsync(new GoalCommitRejected(goal, CommitRejection.EvidenceMissing));
    }

    [Fact]
    public async Task The_goals_first_baseline_receipt_of_the_verifier_is_the_one_compared()
    {
        GoalId goal = await StartGoalAsync();
        await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true, results: OneOfThree);
        await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, baseline: true, results: new TestResults(3, 0, ["A", "B"]));
        VerificationId test = await ReceiptAsync(goal, "dotnet.test", VerificationStatus.Failed, results: new TestResults(3, 0, ["B"]));
        VerificationId build = await ReceiptAsync(goal, "dotnet.build");
        await CommittingAsync(goal);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalCompleted(goal, Revision, [test, build], Config, []));
    }

    [Theory]
    [InlineData("on a passed receipt")]
    [InlineData("on a build")]
    [InlineData("with no failing test")]
    [InlineData("out of order")]
    [InlineData("naming a test twice")]
    [InlineData("with an empty name")]
    [InlineData("with more failures than tests")]
    public async Task Results_that_are_not_a_failed_test_runs_or_not_well_formed_are_refused(string variant)
    {
        GoalId goal = await StartGoalAsync();
        (VerifierKind kind, VerificationStatus status, TestResults results) = variant switch
        {
            "on a passed receipt" => (VerifierKind.Test, VerificationStatus.Passed, OneOfThree),
            "on a build" => (VerifierKind.Build, VerificationStatus.Failed, OneOfThree),
            "with no failing test" => (VerifierKind.Test, VerificationStatus.Failed, new TestResults(3, 0, [])),
            "out of order" => (VerifierKind.Test, VerificationStatus.Failed, new TestResults(3, 0, ["B", "A"])),
            "naming a test twice" => (VerifierKind.Test, VerificationStatus.Failed, new TestResults(3, 0, ["A", "A"])),
            "with an empty name" => (VerifierKind.Test, VerificationStatus.Failed, new TestResults(3, 0, [string.Empty])),
            _ => (VerifierKind.Test, VerificationStatus.Failed, new TestResults(1, 1, ["A"])),
        };
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");

        await RejectedAsync(
            ErrorCodes.PayloadInvalid,
            new OpSucceeded(check, Text, EffectCertainty.Committed),
            new VerificationRecorded(VerificationId.New(Journal.Ids), check, "dotnet.test", kind, Config, Sha256Digest.Compute("argv"u8), 1, status, Revision, Revision, output, false, [], goal, results));
    }

    private async Task<VerificationId> BaselineAsync(GoalId goal)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.ListReceiptsAsync(Session.SessionId, Ct)).First(receipt => receipt.GoalId == goal && receipt.Baseline).ReceiptId;
    }
}
