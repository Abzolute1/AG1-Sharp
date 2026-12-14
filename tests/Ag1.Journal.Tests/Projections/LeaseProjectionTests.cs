using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The <c>lease.*</c> rules of design spec P4.4 contract 6 (plan revision 35, schema 6 D6): an artifact of the
/// session pinned for 1 to 1,440 minutes, at most 16 at once, a re-lease renews, the expiry computed from the stamped
/// time, never released as expired before it, and no turn admitted while an active lease has expired. A receipt
/// releases what it cites in its own event, never through <c>lease.released</c>.
/// </summary>
public sealed class LeaseProjectionTests : OpenJournalTest
{
    private const int ActiveLimit = 16;

    private static readonly Sha256Digest Text = Sha256Digest.Compute("output"u8);
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);

    [Fact]
    public async Task A_lease_is_granted_with_the_expiry_the_journal_computes_and_a_re_lease_renews_it()
    {
        ArtifactId artifact = await ArtifactAsync();
        DateTimeOffset start = Journal.Clock.GetUtcNow();

        AppendReceipt granted = await Session.AppendAsync(new LeaseGranted(artifact, 120));
        Assert.Equal(new LeaseRow(Session.SessionId, artifact, 120, Active: true, null, null, granted.FirstSeq, start.AddMinutes(120), null), Assert.Single(await LeasesAsync()));

        Journal.Clock.Advance(TimeSpan.FromMinutes(30));
        AppendReceipt renewed = await Session.AppendAsync(new LeaseGranted(artifact, 60));
        LeaseRow row = Assert.Single(await LeasesAsync());
        Assert.Equal((60, renewed.FirstSeq, start.AddMinutes(90)), (row.Minutes, row.GrantedSeq, row.ExpiresUtc));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_lease_outside_its_limits_or_of_another_sessions_artifact_is_refused()
    {
        ArtifactId artifact = await ArtifactAsync();
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await RejectedAsync(ErrorCodes.PayloadInvalid, new LeaseGranted(artifact, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new LeaseGranted(artifact, 1_441));
        await RejectedAsync(ErrorCodes.EntityNotFound, new LeaseGranted(ArtifactId.New(Journal.Ids), 10));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new LeaseGranted(artifact, 10)));

        await Session.AppendAsync(new LeaseGranted(artifact, 1), new LeaseGranted(artifact, 1_440));
    }

    [Fact]
    public async Task The_seventeenth_active_lease_is_refused_but_a_renewal_and_a_lease_after_a_release_are_not()
    {
        var artifacts = new List<ArtifactId>();
        for (int index = 0; index <= ActiveLimit; index++)
        {
            artifacts.Add(await ArtifactAsync());
        }

        for (int index = 0; index < ActiveLimit; index++)
        {
            await Session.AppendAsync(new LeaseGranted(artifacts[index], 10));
        }

        Ag1Exception full = await RejectedAsync(ErrorCodes.ProjectionCapacity, new LeaseGranted(artifacts[ActiveLimit], 10));
        Assert.Equal(ErrorClass.Capacity, full.Class);
        await Session.AppendAsync(new LeaseGranted(artifacts[0], 20));
        await Session.AppendAsync(new LeaseReleased(artifacts[1], LeaseRelease.Released), new LeaseGranted(artifacts[ActiveLimit], 10));
    }

    [Fact]
    public async Task A_lease_is_released_once_and_expires_only_once_its_time_has_come()
    {
        ArtifactId artifact = await ArtifactAsync();
        await Session.AppendAsync(new LeaseGranted(artifact, 5));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new LeaseReleased(artifact, LeaseRelease.Expired));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new LeaseReleased(artifact, LeaseRelease.Receipt));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new LeaseReleased(artifact, LeaseRelease.None));
        Journal.Clock.Advance(TimeSpan.FromMinutes(5));
        AppendReceipt expired = await Session.AppendAsync(new LeaseReleased(artifact, LeaseRelease.Expired));

        LeaseRow row = Assert.Single(await LeasesAsync());
        Assert.Equal((false, LeaseRelease.Expired, expired.FirstSeq), (row.Active, row.Ended, row.ClosedSeq));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new LeaseReleased(artifact, LeaseRelease.Released));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new LeaseReleased(ArtifactId.New(Journal.Ids), LeaseRelease.Released));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task No_turn_is_admitted_while_an_active_lease_has_expired_and_releasing_it_first_admits_the_turn()
    {
        ArtifactId artifact = await ArtifactAsync();
        await Session.AppendAsync(new LeaseGranted(artifact, 1));
        Journal.Clock.Advance(TimeSpan.FromMinutes(1));

        await RejectedAsync(ErrorCodes.PreconditionViolated, Started());
        await Session.AppendAsync(new LeaseReleased(artifact, LeaseRelease.Expired), Started());
    }

    [Fact]
    public async Task The_leases_of_a_closed_session_do_not_change()
    {
        ArtifactId artifact = await ArtifactAsync();
        await Session.AppendAsync(new LeaseGranted(artifact, 10));
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new LeaseReleased(artifact, LeaseRelease.Released));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new LeaseGranted(artifact, 10));
    }

    private TurnStarted Started() => new(TurnId.New(Journal.Ids), Prompt, 6, Surface, Session.Policy);

    private async Task<ArtifactId> ArtifactAsync()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(operation, Text);
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await Session.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, Text, 6, "shell", operation, Selector: "output"));
        return artifact;
    }

    private async Task<IReadOnlyList<LeaseRow>> LeasesAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListLeasesAsync(Session.SessionId, Ct);
    }
}
