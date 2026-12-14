using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The rules of <c>verify.recorded</c>, design spec P4.4 contract 8 (plan revision 35, schema 6 D11): a receipt is
/// made in the batch that settles a <c>check</c> operation of the session, after its outcome (plan revision 41, R5),
/// names its output, passes only with exit 0, is a baseline
/// only for a goal not yet changed, and releases in the same event the leases it cites. A passed receipt is also what
/// lets a focus name a checkpoint and an episode close completed.
/// </summary>
public sealed class ReceiptProjectionTests : OpenJournalTest
{
    private const string File = "file:src/a.cs@sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";

    private static readonly Sha256Digest Text = Sha256Digest.Compute("output"u8);
    private static readonly Sha256Digest Config = Sha256Digest.Compute("config"u8);
    private static readonly Sha256Digest Argv = Sha256Digest.Compute("argv"u8);
    private static readonly Sha256Digest Revision = Sha256Digest.Compute("revision"u8);

    [Fact]
    public async Task A_receipt_after_the_outcome_of_its_check_is_recorded_and_releases_the_leases_it_cites()
    {
        ArtifactId leased = await ArtifactAsync();
        await Session.AppendAsync(new LeaseGranted(leased, 30));
        OperationId check = await Session.StartNewOperationAsync("check");
        VerificationId receipt = VerificationId.New(Journal.Ids);
        ArtifactId output = ArtifactId.New(Journal.Ids);

        // The order a check settles in: its outcome, its output, its receipt (plan revision 41, R5).
        AppendReceipt recorded = await Session.AppendAsync(
            Succeeded(check), new ArtifactRecorded(output, ArtifactKind.Output, Text, 6, "check", check, Selector: "output"), Receipt(receipt, check, output) with { ReleasedLeases = [leased] });

        Seq seq = new(recorded.FirstSeq.Value + 2);
        Assert.Equal(
            new ReceiptRow(receipt, Session.SessionId, null, check, "dotnet.test", VerifierKind.Test, Config, Argv, 0, VerificationStatus.Passed, Revision, Revision, output, false, seq),
            Assert.Single(await ReceiptsAsync()));
        LeaseRow lease = Assert.Single(await LeasesAsync());
        Assert.Equal((false, LeaseRelease.Receipt, receipt, seq), (lease.Active, lease.Ended, lease.ReleasedBy, lease.ClosedSeq));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_check_that_failed_has_its_receipt_after_its_outcome()
    {
        OperationId check = await Session.StartNewOperationAsync("check");
        ArtifactId output = await ArtifactAsync();

        await Session.AppendAsync(
            new OpFailed(check, Text, EffectCertainty.Committed, ErrorCodes.ToolTimedOut.Value),
            Receipt(VerificationId.New(Journal.Ids), check, output) with { Status = VerificationStatus.TimedOut, ExitCode = -1 });

        Assert.Equal(VerificationStatus.TimedOut, Assert.Single(await ReceiptsAsync()).Status);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_receipt_is_made_only_in_the_batch_that_settles_a_check_operation_of_the_session_after_its_outcome()
    {
        ArtifactId output = await ArtifactAsync();
        OperationId other = await Session.StartNewOperationAsync("shell");
        OperationId proposed = await Session.ProposeAsync(kind: "check");
        OperationId started = await Session.StartNewOperationAsync("check");
        OperationId settledBefore = await Session.StartNewOperationAsync("check");
        await Session.SucceedAsync(settledBefore, Text);
        SessionScript otherSession = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await otherSession.StartNewOperationAsync("check");

        await RejectedAsync(ErrorCodes.PreconditionViolated, Succeeded(other), Receipt(VerificationId.New(Journal.Ids), other, output));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Receipt(VerificationId.New(Journal.Ids), proposed, output));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Receipt(VerificationId.New(Journal.Ids), started, output));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Receipt(VerificationId.New(Journal.Ids), started, output), Succeeded(started));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Receipt(VerificationId.New(Journal.Ids), settledBefore, output));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Receipt(VerificationId.New(Journal.Ids), theirs, output));
    }

    [Fact]
    public async Task A_receipt_outside_its_rules_is_refused()
    {
        ArtifactId output = await ArtifactAsync();
        ArtifactId released = await ArtifactAsync();
        await Session.AppendAsync(new LeaseGranted(released, 10), new LeaseReleased(released, LeaseRelease.Released));
        OperationId check = await Session.StartNewOperationAsync("check");
        VerificationId id = VerificationId.New(Journal.Ids);
        VerificationRecorded good = Receipt(id, check, output);
        OpSucceeded settles = Succeeded(check);
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();
        await other.SucceedAsync(theirs, Text);
        ArtifactId theirOutput = ArtifactId.New(Journal.Ids);
        await other.AppendAsync(new ArtifactRecorded(theirOutput, ArtifactKind.Output, Text, 6, "shell", theirs, Selector: "output"));

        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { Kind = VerifierKind.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { Status = VerificationStatus.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { VerifierId = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { VerifierId = "Dotnet.Test" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { VerifierId = new string('a', 129) });
        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { ExitCode = 1 });
        await RejectedAsync(ErrorCodes.EntityNotFound, settles, good with { OutputArtifact = ArtifactId.New(Journal.Ids) });
        await RejectedAsync(ErrorCodes.EntityNotFound, settles, good with { OutputArtifact = theirOutput });
        await RejectedAsync(ErrorCodes.PreconditionViolated, settles, good with { ReleasedLeases = [released] });
        await RejectedAsync(ErrorCodes.EntityNotFound, settles, good with { GoalId = GoalId.New(Journal.Ids) });
        await RejectedAsync(ErrorCodes.PreconditionViolated, settles, good with { Baseline = true });
        await RejectedAsync(ErrorCodes.PayloadInvalid, settles, good with { ReleasedLeases = [output, output] });
        await RejectedAsync(ErrorCodes.PreconditionViolated, settles, good with { ReleasedLeases = [output] });

        await Session.AppendAsync(settles, good with { Status = VerificationStatus.Failed, ExitCode = 1, VerifierId = new string('a', 128) });
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, good);
    }

    [Fact]
    public async Task A_passed_receipt_lets_the_focus_name_a_checkpoint_and_an_episode_close_completed_and_a_failed_one_does_not()
    {
        OperationId check = await Session.StartNewOperationAsync("check");
        ArtifactId output = await ArtifactAsync();
        VerificationId passed = VerificationId.New(Journal.Ids);
        VerificationId failed = VerificationId.New(Journal.Ids);
        await Session.AppendAsync(Succeeded(check), Receipt(passed, check, output), Receipt(failed, check, output) with { Status = VerificationStatus.Failed, ExitCode = 2 });
        TaskEntryId verified = TaskEntryId.New(Journal.Ids);
        TaskEntryId unverified = TaskEntryId.New(Journal.Ids);
        await Session.AppendAsync(
            new TaskAdded(verified, TaskEntryKind.Result, "The tests pass.", [File, "verify:" + passed]),
            new TaskAdded(unverified, TaskEntryKind.Result, "The tests fail.", ["verify:" + failed]));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskFocusSet(CheckpointId: unverified));
        await Session.AppendAsync(new TaskFocusSet(CheckpointId: verified));

        EpisodeId episode = EpisodeId.New(Journal.Ids);
        long first = (await Session.AppendAsync(new EpisodeOpened(episode, "Make the tests pass"))).FirstSeq.Value;
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeClosed(episode, EpisodeOutcome.Completed, [new EpisodeClaim(TaskEntryKind.Result, "Failed.", ["verify:" + failed])], first, first));
        await Session.AppendAsync(new EpisodeClosed(episode, EpisodeOutcome.Completed, [new EpisodeClaim(TaskEntryKind.Result, "Passed.", ["verify:" + passed])], first, first));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_receipts_of_a_closed_session_are_not_recorded()
    {
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, Succeeded(check), Receipt(VerificationId.New(Journal.Ids), check, output));
    }

    private static OpSucceeded Succeeded(OperationId operation) => new(operation, Text, EffectCertainty.Committed);

    private static VerificationRecorded Receipt(VerificationId id, OperationId check, ArtifactId output) =>
        new(id, check, "dotnet.test", VerifierKind.Test, Config, Argv, 0, VerificationStatus.Passed, Revision, Revision, output, Baseline: false, []);

    private async Task<ArtifactId> ArtifactAsync()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(operation, Text);
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await Session.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, Text, 6, "shell", operation, Selector: "output"));
        return artifact;
    }

    private async Task<IReadOnlyList<ReceiptRow>> ReceiptsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListReceiptsAsync(Session.SessionId, Ct);
    }

    private async Task<IReadOnlyList<LeaseRow>> LeasesAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListLeasesAsync(Session.SessionId, Ct);
    }
}
