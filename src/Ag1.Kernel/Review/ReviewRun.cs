using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Subagents;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Review;

/// <summary>
/// The independent review of a goal's work (2026-12-10), inside the started <c>check</c> operation that asked for it: a reviewer spawned
/// on the session's stream and created as a session of its own, with none of the session's conversation; the same model, the reading
/// tools of the session in the read-only tier and <c>verdict</c>; nobody to ask for an approval; at most <see cref="MostRequests"/>
/// requests and <see cref="MostMinutes"/> minutes, each request charged to the goal's budget. A reviewer that ends its answer without a
/// verdict is reminded once. The verdict, its quotes checked, is the check's result and an artifact of the check; the reviewer's own
/// operations are its session's, so none of them is the goal's and none makes a receipt of the goal stale.
/// </summary>
internal sealed class ReviewRun
{
    /// <summary>The most model requests one review makes.</summary>
    public const int MostRequests = 60;

    /// <summary>The most minutes one review runs.</summary>
    public const int MostMinutes = 20;

    private readonly ExecutionScope _parent;
    private readonly OperationRecord _operation;

    public ReviewRun(ExecutionScope parent, OperationRecord operation)
    {
        _parent = parent;
        _operation = operation;
    }

    private KernelPorts Ports => _parent.Ports;

    /// <summary>Runs the review and returns the check's outcome: its result, the reviewer's end, and the verdict's artifact.</summary>
    public async Task<KernelPlan> PlanAsync(CancellationToken cancellationToken)
    {
        GoalRecord goal = _parent.Record.ActiveGoal ?? throw new ToolException(ErrorCodes.GoalPhaseInvalid, "A review checks a goal's work, and this session has no goal; nothing was run.");
        IToolCatalog verdicts = Ports.Verdicts ?? throw new ToolException(ErrorCodes.VerifierUnavailable, "This build offers a reviewer no verdict tool, so no review can run; nothing was run.");
        string rounds = await ReviewRounds.TextAsync(_parent.Record, goal, Ports.Blobs, cancellationToken).ConfigureAwait(false);
        Sha256Digest before = (await Ports.ToolHost.GetWorkspaceRevisionAsync(_parent.Record.SessionId, _parent.Record.WorkspaceId, WorkspaceRevisionMode.Content, cancellationToken).ConfigureAwait(false)).Revision;

        SubagentId id = SubagentIds.Of(_operation.Id);
        var limits = new SubagentLimits(SubagentLimits.NoLimitCount, MostMinutes * 60_000L, SubagentLimits.NoLimit);
        var spawned = new SubagentSpawned(id, _operation.Id, SubagentProfile.Explore, SessionId.New(Ports.Ids), limits, Role: SubagentRoles.Review);
        await _parent.Journal.AppendAsync(spawned).ConfigureAwait(false);
        var journal = new SessionJournal(Ports.Journal, Ports.Reader, Ports.Ids, new SessionRecord(spawned.ChildSessionId) { InheritedMode = _parent.Mode });
        await journal.AppendAsync([new SessionCreated(_parent.Record.WorkspaceId, _parent.Record.PolicyRevision, ParentSessionId: _parent.Record.SessionId, SubagentId: id), .. ChildTaint.Inherited(_parent.Record, journal.Record)]).ConfigureAwait(false);

        var desk = new VerdictDesk(new ReviewGoal(goal.Started));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using ITimer clock = Ports.Time.CreateTimer(static state => ((CancellationTokenSource)state!).Cancel(), stop, TimeSpan.FromMinutes(MostMinutes), Timeout.InfiniteTimeSpan);
        var tap = new ReviewTap(desk, stop);
        journal.Tap = tap;
        await _parent.Journal.AppendAsync(new SubagentRunning(id, 1)).ConfigureAwait(false);

        // The owner may stop the reviewer from the session panel, as any child (C34).
        Ports.Children.Register(id, stop);
        (TurnResult? turn, int requests, bool reminded) = (null, 0, false);
        try
        {
            KernelPorts ports = Ports with { Catalog = new ReviewCatalog(Ports.Catalog, verdicts, desk) };
            var assembler = new ContextAssembler(journal.Record, ports.Catalog, ports.Ids, Options(MostRequests), cold: false);
            var results = new ToolResultResolver(journal.Record, ports.Catalog, ports.Blobs);
            string prompt = ReviewPrompt.First(goal.Started, rounds);
            while (true)
            {
                tap.Supervisor = new ChildSupervisor(_parent, journal, id, run: 1, limits, _parent.Options.MaxOutputTokens, requests) { Stop = stop, Repeatable = KernelTools.Verdict };
                var runner = new TurnRunner(journal, ports, Options(MostRequests - requests), ReviewPresenter.Nobody, assembler, results, observer: null, _parent.Watch);
                turn = await runner.RunAsync(prompt, stop.Token).ConfigureAwait(false);
                requests += turn.Requests;

                // One reminder, for a reviewer that ended its answer without any verdict and has requests left.
                if (reminded || desk.Latest is not null || turn.Outcome != TurnOutcome.EndTurn || requests >= MostRequests || stop.IsCancellationRequested || tap.Supervisor.Failure is not null)
                {
                    break;
                }

                reminded = true;
                prompt = ReviewPrompt.Remind;
                // A new supervisor checkpoints as a first; the child, checkpointed by the last, runs again first.
                if (_parent.Record.Subagents.Find(id) is { State: "Checkpointed" })
                {
                    await _parent.Journal.AppendAsync(new SubagentRunning(id, 1)).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Ports.Children.Unregister(id);
        }

        string? stopped = Ports.Children.StoppedFor(id);
        string why = Why(turn, requests, tap, stopped, cancellationToken.IsCancellationRequested, reminded);
        ReviewVerdict verdict = desk.Final is null && tap.Supervisor?.Failure is { } failure && failure.Contains("budget", StringComparison.Ordinal)
            // Said plainly, whatever verdict there was so far: the owner reads that the budget, not the reviewer, ended it (2026-12-10).
            ? (desk.Latest?.Verdict ?? ReviewVerdict.None(why)) with { Without = why }
            : Verdict(desk, why);
        return await new ReviewEnd(_parent, _operation, journal, id, desk).PlanAsync(verdict, requests, before).ConfigureAwait(false);
    }

    /// <summary>
    /// The options of a reviewer's turn of at most <paramref name="requests"/> requests: read-only, no child, no orchestration, and no
    /// skill, so that no list, load or suggestion of one reaches the reviewer (skills of 2026-12-10).
    /// </summary>
    private KernelOptions Options(int requests) => _parent.Options with
    {
        MaxRequestsPerTurn = Math.Max(1, requests),
        MaxTier = ContainmentTier.ReadOnly,
        Agents = 1,
        Ultra = false,
        Skills = null,
    };

    /// <summary>
    /// The review's verdict: the final one; else, failed, the latest given, with why it never became final; else none, failed, with why.
    /// </summary>
    private static ReviewVerdict Verdict(VerdictDesk desk, string why) =>
        desk.Final?.Verdict ?? (desk.Latest is { } latest ? latest.Verdict with { Without = "the review ended before its verdict was final: " + why } : ReviewVerdict.None("the review ended without a verdict: " + why));

    /// <summary>Why the reviewer's turns ended where they did.</summary>
    private static string Why(TurnResult? turn, int requests, ReviewTap tap, string? stopped, bool parentStopped, bool reminded) =>
        stopped is not null ? "the owner stopped it (" + stopped + ")"
        : tap.Supervisor?.Failure is { } budget && budget.Contains("budget", StringComparison.Ordinal)
            ? string.Create(CultureInfo.InvariantCulture, $"the goal's budget ran out during the review, after {requests} of its requests, so the reviewer was stopped before its verdict was final; resume the goal with more budget and ask for the review again")
        : tap.Supervisor?.Failure is { } failure ? failure
        : parentStopped ? "the goal's turn was stopped"
        : turn is null ? "it did not start"
        : turn.Outcome == TurnOutcome.RequestLimit || requests >= MostRequests ? string.Create(CultureInfo.InvariantCulture, $"it reached its limit of {MostRequests} requests")
        : turn.Outcome == TurnOutcome.Cancelled ? string.Create(CultureInfo.InvariantCulture, $"it ran out of its {MostMinutes} minutes")
        : turn.Outcome == TurnOutcome.EndTurn ? (reminded ? "it ended its answer without calling verdict, also after a reminder" : "it ended its answer without calling verdict")
        : "its turn ended " + turn.Outcome + ((turn.ErrorMessage ?? turn.Error?.Value) is { } error ? ": " + error : string.Empty);
}
