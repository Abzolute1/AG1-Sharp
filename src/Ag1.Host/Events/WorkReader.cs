using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>
/// <c>work.read</c> (plan revision 89, design notes C34): a session's workers and background tasks, from
/// the <c>subagent.*</c> and <c>job.*</c> events on its stream. A worker's objective is its own session's title; a task's
/// command is the summary of the job call that started it, read from the session's last turns. Nothing here changes anything.
/// </summary>
internal sealed class WorkReader(JournalReader reader, ConversationReader conversations)
{
    private static readonly string[] Families = ["subagent.", "job."];

    public async Task<WorkBody> ReadAsync(WorkReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        StreamId stream = StreamId.ForSession(read.SessionId);
        var workers = new Dictionary<SubagentId, Worker>();
        var tasks = new Dictionary<JobId, Job>();
        // Only the subagent.* and job.* events are read, filtered by the journal (audit 2026-12-02, J3).
        foreach (JournalEvent stored in await StreamOfTypes.ReadFamiliesAsync(reader, stream, Families, cancellationToken).ConfigureAwait(false))
        {
            Collect(EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span), stored.OccurredUtc, workers, tasks);
        }

        IReadOnlyDictionary<OperationId, string> commands = tasks.Count == 0 ? new Dictionary<OperationId, string>() : await CommandsAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        var listedWorkers = new List<WorkerBody>();
        foreach ((SubagentId id, Worker worker) in workers)
        {
            (string? objective, _) = await conversations.Facts.ReadAsync(worker.Child, cancellationToken).ConfigureAwait(false);
            listedWorkers.Add(new WorkerBody(TypedId.Format(id), worker.Profile, objective ?? string.Empty, worker.State, worker.Started, worker.Ended, Cut(worker.Summary), worker.Spawned.Role, worker.Spawned.Item, worker.Spawned.Claims));
        }

        List<BackgroundTaskBody> listedTasks = [.. tasks.Select(pair => new BackgroundTaskBody(
            TypedId.Format(pair.Key),
            Cut(commands.GetValueOrDefault(pair.Value.Operation)) ?? string.Empty,
            pair.Value.State,
            pair.Value.Started,
            pair.Value.Ended,
            pair.Value.ExitCode))];
        return new WorkBody(Order(listedWorkers, static worker => worker.State, static worker => worker.StartedUtc), Order(listedTasks, static task => task.State, static task => task.StartedUtc));
    }

    /// <summary>At most <see cref="WorkLimits.MaxEach"/>: the running first, then the latest started.</summary>
    private static List<T> Order<T>(IEnumerable<T> items, Func<T, string> state, Func<T, DateTimeOffset> started) =>
        [.. items
            .OrderBy(item => string.Equals(state(item), WorkStates.Running, StringComparison.Ordinal) ? 0 : 1)
            .ThenByDescending(started)
            .Take(WorkLimits.MaxEach)];

    private static string? Cut(string? text) =>
        text is null ? null : text.Length <= WorkLimits.MaxText ? text : text[..(WorkLimits.MaxText - 1)] + "…";

    private static void Collect(EventPayload payload, DateTimeOffset at, Dictionary<SubagentId, Worker> workers, Dictionary<JobId, Job> tasks)
    {
        switch (payload)
        {
            case SubagentSpawned spawned:
                workers[spawned.SubagentId] = new Worker(spawned.ChildSessionId, spawned.Profile.ToString().ToLowerInvariant(), at, spawned);
                break;
            case SubagentRunning running when workers.TryGetValue(running.SubagentId, out Worker? worker):
                worker.State = WorkStates.Running;
                break;
            case SubagentCheckpointed checkpointed when workers.TryGetValue(checkpointed.SubagentId, out Worker? worker):
                worker.Summary = checkpointed.Summary;
                break;
            case SubagentSuspended suspended when workers.TryGetValue(suspended.SubagentId, out Worker? worker):
                worker.State = WorkStates.Suspended;
                break;
            case SubagentCompleted completed when workers.TryGetValue(completed.SubagentId, out Worker? worker):
                (worker.State, worker.Summary, worker.Ended) = (WorkStates.Done, completed.Summary, at);
                break;
            case SubagentFailed failed when workers.TryGetValue(failed.SubagentId, out Worker? worker):
                (worker.State, worker.Summary, worker.Ended) = (WorkStates.Failed, failed.Reason, at);
                break;
            case SubagentCancelled cancelled when workers.TryGetValue(cancelled.SubagentId, out Worker? worker):
                (worker.State, worker.Ended) = (WorkStates.Cancelled, at);
                break;
            case JobIntent intent:
                tasks[intent.JobId] = new Job(intent.OperationId, at);
                break;
            case JobRunning running when tasks.TryGetValue(running.JobId, out Job? job):
                job.State = WorkStates.Running;
                break;
            case JobExited exited when tasks.TryGetValue(exited.JobId, out Job? job):
                (job.State, job.ExitCode, job.Ended) = (WorkStates.Exited, exited.ExitCode, at);
                break;
            case JobUnknown unknown when tasks.TryGetValue(unknown.JobId, out Job? job):
                (job.State, job.Ended) = (WorkStates.Unknown, at);
                break;
        }
    }

    /// <summary>The command of each job call in the session's last turns, by the operation it became.</summary>
    private async Task<IReadOnlyDictionary<OperationId, string>> CommandsAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        ConversationBody read = await conversations.ReadAsync(new ConversationReadBody(sessionId, ConversationLimits.MaxTurns), cancellationToken).ConfigureAwait(false);
        var commands = new Dictionary<OperationId, string>();
        foreach (ConversationCallBody call in read.Turns.SelectMany(static turn => turn.Answers).SelectMany(static answer => answer.Calls ?? []))
        {
            if (call.Operation is { } operation && string.Equals(call.Name, Ag1.Tools.ToolNames.Job, StringComparison.Ordinal))
            {
                commands[operation] = call.Summary;
            }
        }

        return commands;
    }

    private sealed class Worker(SessionId child, string profile, DateTimeOffset started, SubagentSpawned spawned)
    {
        public SessionId Child { get; } = child;

        /// <summary>Its spawn: its part, its item and its claims (parallel subagents of 2026-12-03).</summary>
        public SubagentSpawned Spawned { get; } = spawned;

        public string Profile { get; } = profile;

        public DateTimeOffset Started { get; } = started;

        public string State { get; set; } = WorkStates.Running;

        public string? Summary { get; set; }

        public DateTimeOffset? Ended { get; set; }
    }

    private sealed class Job(OperationId operation, DateTimeOffset started)
    {
        public OperationId Operation { get; } = operation;

        public DateTimeOffset Started { get; } = started;

        public string State { get; set; } = WorkStates.Running;

        public int? ExitCode { get; set; }

        public DateTimeOffset? Ended { get; set; }
    }
}
