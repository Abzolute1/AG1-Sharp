using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the <c>job.*</c> events (design spec P4.4 contract 15; plan revision 35,
/// design notes D12): the intent of a started <c>job</c> operation is committed before the launch;
/// at most 20 jobs live and 200 records per session; a job runs only in the epoch of its intent, exits once with the
/// tail of its output, and a job of an earlier epoch becomes unknown, never adopted.
/// </summary>
internal static class JobRules
{
    /// <summary>The tool whose operations start jobs.</summary>
    public const string JobTool = "job";

    /// <summary>The most jobs a session has that have not exited or become unknown.</summary>
    public const int MaxLive = 20;

    /// <summary>The most job records a session keeps.</summary>
    public const int MaxRecords = 200;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case JobIntent intent:
                Intend(intent, session, context, tables);
                break;
            case JobRunning running:
                Run(running, session, context, tables);
                break;
            case JobExited exited:
                Exit(exited, session, context, tables);
                break;
            case JobUnknown unknown:
                Unknown(unknown, session, context, tables);
                break;
        }
    }

    private static void Intend(JobIntent intent, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The jobs of");
        if (tables.Jobs.Find(intent.JobId) is not null)
        {
            throw Reject.AlreadyExists($"Job {intent.JobId}");
        }

        OperationRow operation = OperationRules.Load(intent.OperationId, session, tables);
        if (operation.State != OperationState.Started || !string.Equals(operation.Kind, JobTool, StringComparison.Ordinal))
        {
            throw Reject.Precondition($"A job is started by a started job operation; {operation.OperationId} is a {operation.Kind} operation, {operation.State}.");
        }

        if (tables.Jobs.CountLive(session.SessionId) >= MaxLive || tables.Jobs.CountAll(session.SessionId) >= MaxRecords)
        {
            throw new JournalException(
                ErrorCodes.ProjectionCapacity,
                $"Session {session.SessionId} has {MaxLive} live jobs or {MaxRecords} job records already.");
        }

        tables.Jobs.Write(new JobRow(intent.JobId, session.SessionId, intent.OperationId, intent.CommandDigest, JobState.Intent, null, null, null, context.Epoch, context.OccurredUtc, context.Seq, null));
    }

    private static void Run(JobRunning running, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The jobs of");
        JobRow job = Load(running.JobId, session, tables);
        if (job.State != JobState.Intent || job.Epoch != context.Epoch)
        {
            throw Reject.Precondition($"Job {running.JobId} runs only from its intent, in the epoch of its intent; it is {job.State} from epoch {job.Epoch}.");
        }

        if (running.Pid <= 0)
        {
            throw Reject.InvalidPayload("A running job names its process id.");
        }

        tables.Jobs.Write(job with { State = JobState.Running, Pid = running.Pid });
    }

    private static void Exit(JobExited exited, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The jobs of");
        JobRow job = Load(exited.JobId, session, tables);
        if (job.State != JobState.Running)
        {
            throw Reject.Precondition($"Job {exited.JobId} exits only once it runs; it is {job.State}.");
        }

        if (tables.Artifacts.Find(exited.OutputArtifact)?.SessionId != session.SessionId)
        {
            throw Reject.NotFound($"Output artifact {exited.OutputArtifact} of session {session.SessionId}");
        }

        tables.Jobs.Write(job with { State = JobState.Exited, ExitCode = exited.ExitCode, OutputArtifact = exited.OutputArtifact, ClosedSeq = context.Seq });
    }

    /// <summary>
    /// Recovery's event for a job live from an earlier epoch, and the Kernel's for a live job the session's tool host no longer knows
    /// because the tool host that ran it was replaced (2026-12-12); neither adopts a process. The session may be on its way to being
    /// suspended, so it is not required to be active.
    /// </summary>
    private static void Unknown(JobUnknown unknown, SessionRow session, in EventContext context, JournalTables tables)
    {
        JobRow job = Load(unknown.JobId, session, tables);
        if (job.State == JobState.Unknown && tables.Operations.Find(job.OperationId) is { Effect: EffectCertainty.None, State: OperationState.Failed or OperationState.Cancelled or OperationState.Interrupted })
        {
            // A job closed because its start ended with no effect, which a journal written before 2026-12-12 still held live and
            // recovery marked unknown later: that mark replays as a no-op.
            return;
        }

        if (job.State is not (JobState.Intent or JobState.Running) || job.Epoch.Value > context.Epoch.Value)
        {
            throw Reject.Precondition($"Job {unknown.JobId} becomes unknown only while it is live; it is {job.State} from epoch {job.Epoch}.");
        }

        tables.Jobs.Write(job with { State = JobState.Unknown, ClosedSeq = context.Seq });
    }

    /// <summary>
    /// The operation ended, or its effect was resolved: a job it was to start that never ran is closed when nothing was changed
    /// (2026-12-12; a start the tool host refused stayed live for ever). It is recorded unknown, the one closed state without an exit; an
    /// effect not known to be none may have started it, which stays live until its end is seen or recovery marks it.
    /// </summary>
    public static void Settled(OperationRow operation, in EventContext context, JournalTables tables)
    {
        if (operation.Effect != EffectCertainty.None || operation.State is not (OperationState.Failed or OperationState.Cancelled or OperationState.Interrupted)
            || !string.Equals(operation.Kind, JobTool, StringComparison.Ordinal))
        {
            return;
        }

        foreach (JobRow job in tables.Jobs.ListSession(operation.SessionId).Where(job => job.OperationId == operation.OperationId && job.State == JobState.Intent))
        {
            tables.Jobs.Write(job with { State = JobState.Unknown, ClosedSeq = context.Seq });
        }
    }

    private static JobRow Load(JobId jobId, SessionRow session, JournalTables tables) =>
        tables.Jobs.Find(jobId) is { } job && job.SessionId == session.SessionId
            ? job
            : throw Reject.NotFound($"Job {jobId} of session {session.SessionId}");
}
