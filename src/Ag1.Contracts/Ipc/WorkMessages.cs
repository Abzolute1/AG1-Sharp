using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>work.read</c> (plan revision 89, row D-P6-19; design notes C34): a session's workers (its subagents)
/// and background tasks (its jobs), as its journal records them. Read-only, and open to <c>automation</c>.
/// </summary>
/// <param name="SessionId">The session.</param>
public sealed record WorkReadBody(SessionId SessionId);

/// <summary>The response of <c>work.read</c>: at most <see cref="WorkLimits.MaxEach"/> of each, the running first, then the latest.</summary>
/// <param name="Workers">The session's subagents.</param>
/// <param name="Tasks">The session's background jobs.</param>
public sealed record WorkBody(IReadOnlyList<WorkerBody> Workers, IReadOnlyList<BackgroundTaskBody> Tasks);

/// <summary>One subagent of a session.</summary>
/// <param name="Id">Its id, as the Host formats it.</param>
/// <param name="Profile">Its profile in lower case, for example <c>explore</c>.</param>
/// <param name="Objective">What it was asked to do: its own session's first prompt, cut at 80 characters; empty when unread.</param>
/// <param name="State">One of <see cref="WorkStates"/>.</param>
/// <param name="StartedUtc">When it was spawned.</param>
/// <param name="EndedUtc">When it ended; absent while it runs or is suspended.</param>
/// <param name="Summary">Its last checkpoint's or its end's summary, cut at 200 characters; absent with none.</param>
/// <param name="Role">Its part in an Ultra turn: <c>scout</c>, <c>build</c> or <c>verify</c> (parallel subagents of 2026-12-03); absent outside one.</param>
/// <param name="Item">The work item a builder or a checker works on, from 1; absent otherwise.</param>
/// <param name="Claims">The paths an implement subagent alone may write; absent when it has the whole workspace or writes nothing.</param>
public sealed record WorkerBody(string Id, string Profile, string Objective, string State, DateTimeOffset StartedUtc, DateTimeOffset? EndedUtc = null, string? Summary = null, string? Role = null, int? Item = null, IReadOnlyList<string>? Claims = null);

/// <summary>One background job of a session.</summary>
/// <param name="Id">Its id, as the Host formats it.</param>
/// <param name="Command">Its command line as the model gave it, cut at 200 characters; empty when it cannot be read back.</param>
/// <param name="State">One of <see cref="WorkStates"/>.</param>
/// <param name="StartedUtc">When it was started.</param>
/// <param name="EndedUtc">When it exited; absent while it runs.</param>
/// <param name="ExitCode">Its exit code, once it exited.</param>
public sealed record BackgroundTaskBody(string Id, string Command, string State, DateTimeOffset StartedUtc, DateTimeOffset? EndedUtc = null, int? ExitCode = null);

/// <summary>
/// <c>work.stop</c> (C34, C39): stops one worker or background task of a session at once, outside the mailbox its turn
/// holds. Open to <c>automation</c>, like <c>goal.cancel</c>, and asked of nobody: stopping only takes something away. A
/// task's process is ended at once by its tool host, and its exit is recorded after, through the session (plan revision 95).
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="Kind">One of <see cref="WorkKinds"/>.</param>
/// <param name="Id">The worker's or the task's id, as the Host formats it.</param>
public sealed record WorkStopBody(SessionId SessionId, string Kind, string Id);

/// <summary>The response of <c>work.stop</c>.</summary>
/// <param name="Stopped">Whether it was running and was stopped; false when it had already ended.</param>
public sealed record WorkStopResultBody(bool Stopped);

/// <summary>The kinds of work on the wire.</summary>
public static class WorkKinds
{
    /// <summary>A subagent.</summary>
    public const string Worker = "worker";

    /// <summary>A background job.</summary>
    public const string Task = "task";
}

/// <summary>The words of a worker's or a task's state on the wire.</summary>
public static class WorkStates
{
    /// <summary>It runs.</summary>
    public const string Running = "running";

    /// <summary>A worker waits to be resumed.</summary>
    public const string Suspended = "suspended";

    /// <summary>A worker completed.</summary>
    public const string Done = "done";

    /// <summary>A worker failed.</summary>
    public const string Failed = "failed";

    /// <summary>A worker was cancelled.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>A task's process exited.</summary>
    public const string Exited = "exited";

    /// <summary>The Host lost track of a task, after a restart.</summary>
    public const string Unknown = "unknown";
}

/// <summary>The bounds of <c>work.read</c>.</summary>
public static class WorkLimits
{
    /// <summary>The most workers, and the most tasks, it gives.</summary>
    public const int MaxEach = 20;

    /// <summary>The longest command, summary or objective it gives, in characters.</summary>
    public const int MaxText = 200;
}
