using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// A session's background jobs as its journal records them (schema 6, D12; plan revision 51, J1 to J7): live while
/// their intent or their process is recorded, ended once they exited, were marked unknown, or the operation that was to start them
/// ended without starting anything: failed, cancelled or interrupted with no effect (2026-12-12), as the journal's projection derives it.
/// </summary>
internal sealed class JobsRecord
{
    /// <summary>The most jobs live at once, as the journal counts them.</summary>
    public const int MaxLive = 20;

    /// <summary>The most job records of a session.</summary>
    public const int MaxRecords = 200;

    private readonly Dictionary<JobId, Phase> _jobs = [];
    private readonly Dictionary<JobId, OperationId> _starts = [];

    private enum Phase
    {
        Intent,
        Running,
        Ended,
    }

    /// <summary>How many jobs are recorded in all.</summary>
    public int Count => _jobs.Count;

    /// <summary>How many are live: intended or running.</summary>
    public int Live => _jobs.Values.Count(static phase => phase != Phase.Ended);

    /// <summary>Whether the session started <paramref name="job"/>.</summary>
    public bool Has(JobId job) => _jobs.ContainsKey(job);

    public OperationId StartedBy(JobId job) => _starts[job];

    /// <summary>Whether <paramref name="job"/> is recorded as running, so that its exit is still to be recorded.</summary>
    public bool IsRunning(JobId job) => _jobs.TryGetValue(job, out Phase phase) && phase == Phase.Running;

    /// <summary>The live jobs, intended or running, that an operation <paramref name="startedBy"/> holds started (audit of 2026-12-02, G12).</summary>
    public IReadOnlyList<JobId> LiveStartedBy(Func<OperationId, bool> startedBy) =>
        [.. _jobs.Where(job => job.Value != Phase.Ended && _starts.TryGetValue(job.Key, out OperationId operation) && startedBy(operation)).Select(static job => job.Key)];

    /// <summary>Whether <paramref name="job"/> is live: intended or running.</summary>
    public bool IsLive(JobId job) => _jobs.TryGetValue(job, out Phase phase) && phase != Phase.Ended;

    /// <summary>
    /// The operation <paramref name="operation"/> ended in <paramref name="state"/>, or its effect was resolved, with <paramref name="effect"/>:
    /// a job it was to start and that never ran is ended when nothing was changed (2026-12-12; a start the tool host refused held the goal's
    /// <c>complete</c> for ever). An effect not known to be none may have started it, which stays live until its end is seen or recovery marks it.
    /// </summary>
    public void Settled(OperationId operation, OperationState state, EffectCertainty effect)
    {
        if (effect != EffectCertainty.None || state is not (OperationState.Failed or OperationState.Cancelled or OperationState.Interrupted))
        {
            return;
        }

        foreach (JobId job in _starts.Where(start => start.Value == operation && _jobs[start.Key] == Phase.Intent).Select(static start => start.Key).ToList())
        {
            _jobs[job] = Phase.Ended;
        }
    }

    /// <summary>Applies one job event.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case JobIntent intent:
                _jobs[intent.JobId] = Phase.Intent;
                _starts[intent.JobId] = intent.OperationId;
                break;
            case JobRunning running:
                _jobs[running.JobId] = Phase.Running;
                break;
            case JobExited exited:
                _jobs[exited.JobId] = Phase.Ended;
                break;
            case JobUnknown unknown:
                _jobs[unknown.JobId] = Phase.Ended;
                break;
        }
    }
}
