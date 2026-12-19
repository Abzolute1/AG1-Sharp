using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// The <c>task</c> calls of one answer, run together (parallel subagents of 2026-12-03). They are admitted in call order, at most the
/// session's agents limit at a time; an implement child whose claims overlap a running implement child's waits until that one ends,
/// and a later call that overlaps nothing may go first. Each is the parent's own <c>task</c> operation, as one run alone would be:
/// approved, charged to the parent's goal and journaled the same way. A child that fails is its own call's failure and the others go
/// on; a defect of the harness in one is rethrown once every child has ended. Cancelling the parent's turn stops every child through
/// its own token, and a call not yet admitted is then never started. With <c>waitFor</c>, once that many have succeeded the children
/// still running are stopped and the calls still waiting are refused. Every child takes its turn with one baton
/// (<see cref="TurnTaking"/>), so the same answers write the same journal whatever the timing.
/// </summary>
internal sealed class ParallelStep
{
    /// <summary>Why the rest of a step were stopped or never started.</summary>
    public const string EnoughSucceeded = "enough other subagents of its step had already succeeded";

    private readonly ExecutionScope _scope;
    private readonly Func<ToolCallBlock, CancellationToken, Task> _run;
    private readonly int _limit;
    private readonly TurnTaking _ring = new();
    private readonly List<Member> _pending = [];
    private readonly List<Member> _running = [];
    private readonly List<Member> _members = [];
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _succeeded;
    private int? _enough;
    private bool _stopping;

    /// <summary>A step of <paramref name="scope">the parent's turn</paramref>.</summary>
    /// <param name="scope">The parent's turn.</param>
    /// <param name="run">Runs one call as the parent's own, through the tool call runner.</param>
    /// <param name="limit">The agents that may run at once.</param>
    public ParallelStep(ExecutionScope scope, Func<ToolCallBlock, CancellationToken, Task> run, int limit)
    {
        _scope = scope;
        _run = run;
        _limit = Math.Max(1, limit);
    }

    /// <summary>One call of the step.</summary>
    private sealed class Member(ToolCallBlock call, PreparedToolCall? prepared, TaskCall? task, ChildClaims? writes)
    {
        public ToolCallBlock Call { get; } = call;

        public PreparedToolCall? Prepared { get; } = prepared;

        public TaskCall? Task { get; } = task;

        /// <summary>What it writes when it implements; null for a child that only reads, or a call that is no usable task.</summary>
        public ChildClaims? Writes { get; } = writes;

        /// <summary>Refused, rather than run, when it gets the baton: the step had enough before it began.</summary>
        public bool Skip { get; set; }

        public Exception? Defect { get; set; }
    }

    /// <summary>Whether a call of an answer can be one of a step: a <c>task</c> call.</summary>
    public static bool Joins(ToolCallBlock call) => string.Equals(call.Name, KernelTools.Task, StringComparison.Ordinal);

    /// <summary>Runs the calls, keyed already, and returns once every one has ended.</summary>
    public async Task RunAsync(IReadOnlyList<ToolCallBlock> calls, CancellationToken cancellationToken)
    {
        foreach (ToolCallBlock call in calls)
        {
            _pending.Add(Prepare(call));
        }

        _enough = _pending.Select(static member => member.Task?.WaitFor).Where(static wait => wait is not null).Min();
        Admit(cancellationToken);
        await _done.Task.ConfigureAwait(false);
        if (_pending.Concat(_running).FirstOrDefault() is not null)
        {
            throw new InvalidOperationException("A parallel step ended with calls that never ran.");
        }

        if (_members.Select(static member => member.Defect).OfType<Exception>().FirstOrDefault() is { } defect)
        {
            // The first defect by call order, once every child has ended: the turn fails as it would have with one call.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(defect);
        }
    }

    private Member Prepare(ToolCallBlock call)
    {
        Member member;
        if (!_scope.Ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _))
        {
            member = new Member(call, null, null, null);
        }
        else
        {
            TaskCall task = TaskCall.Read(call.Arguments);
            IReadOnlyList<string>? resumed = task.ResumeFrom is { } earlier ? _scope.Record.Subagents.Find(earlier)?.Spawned.Claims : task.Claims;
            member = new Member(call, prepared, task, task.Profile == SubagentProfile.Implement ? ChildClaims.Of(resumed) : null);
        }

        _members.Add(member);
        return member;
    }

    /// <summary>
    /// Admits what may run now, in call order: called before the first child runs and then only by the child that holds the baton, as
    /// it ends, so the order of admission is the order of the answers and never of the clock.
    /// </summary>
    private void Admit(CancellationToken cancellationToken)
    {
        foreach (Member member in _pending.ToList())
        {
            if (_running.Count >= _limit)
            {
                break;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                // A call never admitted before the turn was cancelled never starts: it was not run.
                _pending.Remove(member);
                continue;
            }

            if (member.Writes is { } writes && _running.Exists(running => running.Writes is { } theirs && theirs.Overlaps(writes)))
            {
                // Its claims overlap a running child's: it waits for that one to end.
                continue;
            }

            _pending.Remove(member);
            _running.Add(member);
            member.Skip |= _stopping;
            TurnTaking.Seat seat = _ring.Join();
            // A defect that escapes a child's own handling ends the step with it, rather than leave the step waiting for ever.
            _ = TurnTaking.RunAsync(seat, () => RunMemberAsync(member, cancellationToken)).ContinueWith(
                static (ended, done) => ((TaskCompletionSource)done!).TrySetException(ended.Exception!.InnerExceptions),
                _done,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        if (_pending.Count == 0 && _running.Count == 0)
        {
            _done.TrySetResult();
        }
    }

    private async Task RunMemberAsync(Member member, CancellationToken cancellationToken)
    {
        try
        {
            if (member.Skip && member.Prepared is { } skipped)
            {
                await new OperationExecutor(_scope).RunAsync(Goals.BudgetGate.Refused(skipped, member.Call.Id, new ToolException(ErrorCodes.SubagentClaimRefused, $"This subagent was not started: {EnoughSucceeded}.")), cancellationToken).ConfigureAwait(false);
            }
            else if (member.Prepared is { } prepared && _scope.Options.Metered?.Price?.Free != true && _scope.Ports.Spend is { } spend && await spend.RefusalAsync(_scope.Record.SessionId, cancellationToken).ConfigureAwait(false) is { } spent)
            {
                // The owner's spend limit starts no more children; one that runs is not stopped by it.
                await new OperationExecutor(_scope).RunAsync(Goals.BudgetGate.Refused(prepared, member.Call.Id, new ToolException(ErrorCodes.SubagentClaimRefused, $"This subagent was not started: {spent}")), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _run(member.Call, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The turn is being cancelled; whatever the call had become is journaled with its outcome.
        }
        catch (Exception defect) when (!Unexpected.IsFatal(defect))
        {
            member.Defect = defect;
        }
        finally
        {
            Ended(member, cancellationToken);
        }
    }

    /// <summary>A child ended, with the baton still held: its success is counted, and what may run now is admitted.</summary>
    private void Ended(Member member, CancellationToken cancellationToken)
    {
        _running.Remove(member);
        if (!_stopping && member.Prepared is not null && Outcome(member) is { State: OperationState.Succeeded } && ++_succeeded >= _enough)
        {
            _stopping = true;
            foreach (Member other in _running)
            {
                if (Outcome(other) is { } started)
                {
                    _scope.Ports.Children.Stop(SubagentIds.Of(started.Id), EnoughSucceeded);
                }
                else
                {
                    other.Skip = true;
                }
            }
        }

        Admit(cancellationToken);
    }

    /// <summary>The parent's operation a member's call became, found as its result is: by the call's key; null while it has none.</summary>
    private OperationRecord? Outcome(Member member) => member.Prepared is { } prepared
        ? _scope.Record.FindByKey(ActionDigests.ComputeIdempotencyKey(_scope.Record.SessionId, _scope.TurnId, member.Call.Id, ActionDigests.ComputeArgsDigest(prepared.Entry.Name, prepared.ArgsCanonical.Span)))
        : null;
}
