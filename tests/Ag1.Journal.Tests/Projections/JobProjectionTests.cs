using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The <c>job.*</c> rules of design spec P4.4 contract 15 (plan revision 35, schema 6 D12): the intent of a started
/// <c>job</c> operation before the launch; at most 20 live jobs and 200 records per session; a job runs only in the
/// epoch of its intent and exits once with its output; and recovery makes a live job of an earlier epoch unknown,
/// never adopting it.
/// </summary>
public sealed class JobProjectionTests : OpenJournalTest
{
    private const int LiveLimit = 20;
    private const int RecordLimit = 200;

    private static readonly Sha256Digest Text = Sha256Digest.Compute("output"u8);
    private static readonly Sha256Digest Command = Sha256Digest.Compute("command binding"u8);

    [Fact]
    public async Task A_job_goes_from_its_intent_to_running_to_exited_with_its_output()
    {
        OperationId operation = await Session.StartNewOperationAsync("job");
        ArtifactId output = await ArtifactAsync();
        JobId job = JobId.New(Journal.Ids);
        DateTimeOffset intended = Journal.Clock.GetUtcNow();

        AppendReceipt intent = await Session.AppendAsync(new JobIntent(job, operation, Command));
        await Session.AppendAsync(new JobRunning(job, 4242));
        AppendReceipt exited = await Session.AppendAsync(new JobExited(job, 3, output));

        JobRow row = Assert.Single(await JobsAsync());
        Assert.Equal(new JobRow(job, Session.SessionId, operation, Command, JobState.Exited, 4242, 3, output, row.Epoch, intended, intent.FirstSeq, exited.FirstSeq), row);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobExited(job, 0, output));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobRunning(job, 4243));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_job_is_started_only_by_a_started_job_operation_and_runs_only_from_its_intent()
    {
        OperationId shell = await Session.StartNewOperationAsync("shell");
        OperationId proposed = await Session.ProposeAsync(kind: "job");
        OperationId operation = await Session.StartNewOperationAsync("job");
        ArtifactId output = await ArtifactAsync();
        JobId job = JobId.New(Journal.Ids);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobIntent(JobId.New(Journal.Ids), shell, Command));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobIntent(JobId.New(Journal.Ids), proposed, Command));
        await Session.AppendAsync(new JobIntent(job, operation, Command));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new JobIntent(job, operation, Command));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobExited(job, 0, output));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new JobRunning(job, 0));
        await RejectedAsync(ErrorCodes.EntityNotFound, new JobRunning(JobId.New(Journal.Ids), 10));
        await Session.AppendAsync(new JobRunning(job, 10));
        await RejectedAsync(ErrorCodes.EntityNotFound, new JobExited(job, 0, ArtifactId.New(Journal.Ids)));

        Ag1.Testing.Journals.SessionScript other = await Ag1.Testing.Journals.SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();
        await other.SucceedAsync(theirs, Text);
        ArtifactId theirOutput = ArtifactId.New(Journal.Ids);
        await other.AppendAsync(new ArtifactRecorded(theirOutput, ArtifactKind.Output, Text, 6, "shell", theirs, Selector: "output"));
        await RejectedAsync(ErrorCodes.EntityNotFound, new JobExited(job, 0, theirOutput));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new JobExited(job, 0, theirOutput)));
    }

    [Fact]
    public async Task Recovery_makes_a_live_job_of_an_earlier_epoch_unknown_and_it_never_runs_again()
    {
        OperationId operation = await Session.StartNewOperationAsync("job");
        ArtifactId output = await ArtifactAsync();
        JobId running = JobId.New(Journal.Ids);
        JobId intended = JobId.New(Journal.Ids);
        JobId finished = JobId.New(Journal.Ids);
        await Session.AppendAsync(new JobIntent(running, operation, Command), new JobRunning(running, 77), new JobIntent(intended, operation, Command));
        await Session.AppendAsync(new JobIntent(finished, operation, Command), new JobRunning(finished, 79), new JobExited(finished, 0, output));

        await ReopenAsync();

        IReadOnlyList<JobRow> jobs = await JobsAsync();
        Assert.Equal([JobState.Unknown, JobState.Unknown, JobState.Exited], jobs.Select(static job => job.State));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => Session.AppendAsync(new JobUnknown(finished)));
        Assert.Equal(OperationState.Interrupted, (await OperationAsync(operation)).State);
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => Session.AppendAsync(new SessionResumed(), new JobRunning(intended, 78)));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_job_whose_start_failed_with_no_effect_is_not_live_and_one_whose_effect_is_unknown_stays_live()
    {
        // A start the tool host refused (2026-12-12): its intent, then op.failed with no effect. The job never ran.
        OperationId refused = await Session.StartNewOperationAsync("job");
        JobId notStarted = JobId.New(Journal.Ids);
        await Session.AppendAsync(new JobIntent(notStarted, refused, Command));
        AppendReceipt failed = await Session.AppendAsync(new OpFailed(refused, Text, EffectCertainty.None, "AG1-TOL-003"));

        // A start whose effect is not known: it may have started, so it stays live until its end is seen or recovery marks it.
        OperationId unsure = await Session.StartNewOperationAsync("job");
        JobId mayRun = JobId.New(Journal.Ids);
        await Session.AppendAsync(new JobIntent(mayRun, unsure, Command));
        await Session.AppendAsync(new OpFailed(unsure, Text, EffectCertainty.Unknown, "AG1-TOL-001"));

        IReadOnlyList<JobRow> jobs = await JobsAsync();
        Assert.Equal([(notStarted, JobState.Unknown, (Seq?)failed.FirstSeq), (mayRun, JobState.Intent, null)], jobs.Select(static job => (job.JobId, job.State, job.ClosedSeq)));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobRunning(notStarted, 11));

        // A journal written before the derivation held it live, and recovery marked it unknown after a restart: that mark still
        // applies, as a no-op, and a replay derives the same.
        await Session.AppendAsync(new JobUnknown(notStarted));
        await ReopenAsync();
        IReadOnlyList<JobRow> replayed = await JobsAsync();
        Assert.Equal([(notStarted, JobState.Unknown, (Seq?)failed.FirstSeq), (mayRun, JobState.Unknown, replayed[1].ClosedSeq)], replayed.Select(static job => (job.JobId, job.State, job.ClosedSeq)));
        Assert.NotNull(replayed[1].ClosedSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_running_job_the_tool_host_no_longer_knows_is_made_unknown_in_its_own_epoch()
    {
        OperationId operation = await Session.StartNewOperationAsync("job");
        JobId job = JobId.New(Journal.Ids);
        await Session.AppendAsync(new JobIntent(job, operation, Command), new JobRunning(job, 12));

        await Session.AppendAsync(new JobUnknown(job));

        Assert.Equal(JobState.Unknown, Assert.Single(await JobsAsync()).State);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobUnknown(job));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobRunning(job, 13));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_twenty_first_live_job_is_refused()
    {
        OperationId operation = await Session.StartNewOperationAsync("job");
        for (int index = 0; index < LiveLimit; index++)
        {
            await Session.AppendAsync(new JobIntent(JobId.New(Journal.Ids), operation, Command));
        }

        Ag1Exception full = await RejectedAsync(ErrorCodes.ProjectionCapacity, new JobIntent(JobId.New(Journal.Ids), operation, Command));
        Assert.Equal(ErrorClass.Capacity, full.Class);
    }

    [Fact]
    public async Task The_two_hundred_and_first_job_record_is_refused_though_none_is_live()
    {
        for (int round = 0; round < RecordLimit / LiveLimit; round++)
        {
            OperationId operation = await Session.StartNewOperationAsync("job");
            for (int index = 0; index < LiveLimit; index++)
            {
                await Session.AppendAsync(new JobIntent(JobId.New(Journal.Ids), operation, Command));
            }

            await ReopenAsync();
            await Session.AppendAsync(new SessionResumed());
        }

        OperationId last = await Session.StartNewOperationAsync("job");
        await RejectedAsync(ErrorCodes.ProjectionCapacity, new JobIntent(JobId.New(Journal.Ids), last, Command));
    }

    [Fact]
    public async Task The_jobs_of_a_closed_session_do_not_start()
    {
        OperationId operation = await Session.StartNewOperationAsync("job");
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new JobIntent(JobId.New(Journal.Ids), operation, Command));
    }

    private async Task<ArtifactId> ArtifactAsync()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(operation, Text);
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await Session.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, Text, 6, "shell", operation, Selector: "output"));
        return artifact;
    }

    private async Task<IReadOnlyList<JobRow>> JobsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListJobsAsync(Session.SessionId, Ct);
    }
}
