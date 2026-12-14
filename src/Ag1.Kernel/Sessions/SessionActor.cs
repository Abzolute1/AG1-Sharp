using System.Threading.Channels;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// One session (design spec §7.1 CO-2, CO-4): one task, one bounded mailbox, and exclusive ownership of the
/// session's state. Everything that changes the session goes through the mailbox and so happens in order; the
/// one thing that does not wait its turn is cancelling the turn that is running.
/// </summary>
public sealed class SessionActor : IAsyncDisposable
{
    private const int MailboxCapacity = 256;

    private readonly KernelPorts _ports;
    private KernelOptions _options;
    private readonly IApprovalPresenter _presenter;
    private readonly ISessionObserver? _observer;
    private readonly SessionJournal _journal;
    private ToolResultResolver _results;
    private readonly Channel<Func<Task>> _mailbox = Channel.CreateBounded<Func<Task>>(new BoundedChannelOptions(MailboxCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private readonly CancellationTokenSource _closing = new();
    private readonly OwnerJobStops _jobStops = new();
    private readonly OwnerWords _words = new();
    private readonly Task _loop;
    private ContextAssembler _assembler;
    private List<FileChangeCall> _changes = [];
    private CancellationTokenSource? _turn;
    private PolicyWatch? _watch;
    private int _stopped;
    private int _cancelsAsked;
    private int _stopping;

    private SessionActor(KernelPorts ports, KernelOptions options, IApprovalPresenter presenter, ISessionObserver? observer, SessionRecord record)
    {
        // The MCP tools are offered only to a session that has servers to use them on (plan revision 112, C11).
        _ports = OfferedCatalog.For(ports);
        _options = options;
        _presenter = presenter;
        _observer = observer;
        _journal = new SessionJournal(_ports.Journal, _ports.Reader, _ports.Ids, record);
        _results = new ToolResultResolver(record, _ports.Catalog, _ports.Blobs) { Shelf = () => _options.Skills };
        _assembler = NewAssembler(cold: false);
        _loop = Task.Run(RunAsync);
    }

    /// <summary>The session.</summary>
    public SessionId SessionId => _journal.Record.SessionId;

    /// <summary>Creates a session for a workspace. It is active at once.</summary>
    public static Task<SessionActor> CreateAsync(KernelPorts ports, KernelOptions options, WorkspaceId workspaceId, IApprovalPresenter presenter, ISessionObserver? observer, CancellationToken cancellationToken) =>
        CreateAsync(ports, options, workspaceId, new SessionStart(), presenter, observer, cancellationToken);

    /// <summary>
    /// Creates a session for a workspace with what was decided before it existed: its id, and its own mode with the
    /// approval that allowed a looser one (revision 19, B-P3-07; revision 26). It is active at once.
    /// </summary>
    public static async Task<SessionActor> CreateAsync(KernelPorts ports, KernelOptions options, WorkspaceId workspaceId, SessionStart start, IApprovalPresenter presenter, ISessionObserver? observer, CancellationToken cancellationToken)
    {
        (PolicyDocument policy, _) = await PolicyReader.LoadAsync(ports.Reader, cancellationToken).ConfigureAwait(false);
        var actor = new SessionActor(ports, options, presenter, observer, new SessionRecord(start.SessionId ?? SessionId.New(ports.Ids)));
        await actor._journal.AppendAsync(new SessionCreated(workspaceId, policy.Revision, start.Mode, start.ModeApprovalId)).ConfigureAwait(false);
        return actor;
    }

    /// <summary>
    /// Opens a session that exists in the journal, with its history rebuilt. After a restart it is suspended and
    /// takes no prompt until it is resumed.
    /// </summary>
    /// <exception cref="JournalException"><see cref="ErrorCodes.EntityNotFound"/>: the journal has no such session.</exception>
    public static async Task<SessionActor> OpenAsync(KernelPorts ports, KernelOptions options, SessionId sessionId, IApprovalPresenter presenter, ISessionObserver? observer, CancellationToken cancellationToken)
    {
        SessionRecord record = await SessionJournal.LoadAsync(ports.Reader, sessionId, cancellationToken).ConfigureAwait(false);
        if (record.Version == default)
        {
            throw new JournalException(ErrorCodes.EntityNotFound, $"Session {sessionId} does not exist.");
        }

        var actor = new SessionActor(ports, options, presenter, observer, record);
        await actor.RebuildAsync(cold: true, cancellationToken).ConfigureAwait(false);
        return actor;
    }

    /// <summary>The session as it stands.</summary>
    public Task<SessionSummary> DescribeAsync() => PostAsync(() =>
    {
        SessionRecord record = _journal.Record;
        return Task.FromResult(new SessionSummary(record.SessionId, record.WorkspaceId, record.State, record.Tainted, record.Turns.Count, record.PolicyRevision) { Mode = record.Mode });
    });

    /// <summary>Runs one turn for <paramref name="prompt"/> and returns how it ended.</summary>
    /// <exception cref="Ag1Exception">The session is not active, or the prompt is not usable.</exception>
    public Task<TurnResult> PromptAsync(string prompt, CancellationToken cancellationToken) => PromptAsync(prompt, pick: null, cancellationToken);

    /// <summary>
    /// Runs one turn for <paramref name="prompt"/>, which the owner sent by pressing the reply <paramref name="pick"/> of the session's open
    /// offer when it is given (the decision card of 2026-12-10): the journal records the offer answered by that reply when the prompt is its
    /// text exactly, else by the owner's own words.
    /// </summary>
    /// <remarks>A reply to the harness's offer to plan a large goal first (2026-12-11) starts the goal that waits, as the reply says.</remarks>
    public Task<TurnResult> PromptAsync(string prompt, OfferPick? pick, CancellationToken cancellationToken) =>
        PostAsync(() => PlanOffer.Answer(_journal.Record.Offers, prompt, pick) is { } answered
            // A skill the goal started with /name is not placed again: the offer's turn holds it, and the model is given that turn (2026-12-11).
            ? StartGoalTurnAsync(answered.Spec, offers: false, answered.Pick, cancellationToken)
            : FollowAsync(RunTurnAsync(prompt, beforeModel: null, cancellationToken, pick: pick), cancellationToken));

    /// <summary>
    /// Stops the child <paramref name="id"/> at once, if it runs (plan revision 89, C34). It does not go through the mailbox, which
    /// the turn that runs the child holds. False when the child does not run.
    /// </summary>
    public bool StopChild(SubagentId id) => _ports.Children.Stop(id);

    /// <summary>How many of its subagents run now (parallel subagents of 2026-12-03).</summary>
    public int ChildrenRunning => _ports.Children.Count;

    /// <summary>
    /// Records the owner's stop of <paramref name="job"/>, whose process the Host has already ended through its tool host (plan
    /// revision 95, C39). It does not wait for the mailbox, which a running turn holds: that turn records it before it next asks
    /// the model, and the mailbox's own item records it at once when no turn runs. Either writes <c>job.exited</c> as the job's calls do.
    /// </summary>
    public void RecordJobStop(JobId job)
    {
        _jobStops.Add(job);

        // A full mailbox has work ahead, after which the stops are recorded by the next turn's first step.
        _ = _mailbox.Writer.TryWrite(RecordStopsAsync);
    }

    /// <summary>The session's record as the actor holds it, for a test.</summary>
    internal SessionRecord Record => _journal.Record;

    /// <summary>The children that run now, for a test.</summary>
    internal IReadOnlyCollection<SubagentId> RunningChildren => _ports.Children.Running;

    /// <summary>
    /// Starts a goal (P4.4 contract 1; plan revision 43, G2): a turn whose prompt is the goal's statement, in which the
    /// goal is started before the model is first asked.
    /// </summary>
    /// <exception cref="Ag1Exception">The session already has a goal that has not ended, or the spec is outside its limits.</exception>
    public Task<TurnResult> StartGoalAsync(GoalSpec spec, CancellationToken cancellationToken) => StartGoalAsync(spec, owner: true, cancellationToken);

    /// <summary>
    /// Starts a goal as <see cref="StartGoalAsync(GoalSpec, CancellationToken)"/> does, for the owner or not (row D-P8-115): a spec with no
    /// budgets takes the default rule for the session's model (no limit on one that costs nothing, Standard otherwise), and a goal with
    /// no limit on a priced model is the owner's alone.
    /// </summary>
    /// <exception cref="Ag1Exception">
    /// The session already has a goal that has not ended, the spec is outside its limits, or <see cref="ErrorCodes.RoleNotPermitted"/>.
    /// </exception>
    public Task<TurnResult> StartGoalAsync(GoalSpec spec, bool owner, CancellationToken cancellationToken) => PostAsync(async () =>
    {
        if (_journal.Record.ActiveGoal is { } active)
        {
            throw new Ag1Exception(ErrorCodes.GoalInProgress, $"Session {SessionId} pursues goal {active.Id}, which is {active.Phase}; a session pursues one goal at a time. Cancel it first.");
        }

        // The default follows what the goal costs on the model this turn will ask (row D-P8-115).
        await ReconfigureAsync(cancellationToken).ConfigureAwait(false);
        bool? priced = GoalSpec.Priced(_options);
        if (!owner && priced == true && spec.Budgets is { AnyUnlimited: true })
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "A goal with no limit on a model that is paid for is the owner's to start. Start it from the desktop app, or from ag1s at a console whose input and output are not redirected, or give it limits.");
        }

        spec = spec.WithDefault(priced);
        spec.Validate();
        return await StartGoalTurnAsync(spec, owner && spec.Mode == GoalMode.Direct && !spec.NoPlanOffer && _options.OffersPlanFirst?.Invoke() == true, pick: null, cancellationToken).ConfigureAwait(false);
    });

    /// <summary>The turn that starts <paramref name="spec"/>, or that offers to plan it first when <paramref name="offers"/> and it is large.</summary>
    private Task<TurnResult> StartGoalTurnAsync(GoalSpec spec, bool offers, OfferPick? pick, CancellationToken cancellationToken)
    {
        return FollowAsync(RunTurnAsync(spec.Opening(), async (scope, executor, stop) => await new GoalStarter(scope, executor).StartAsync(spec, stop, offers ? await PlanOffer.OfferOrReadAsync(spec, scope, executor, stop).ConfigureAwait(false) : null).ConfigureAwait(false), cancellationToken, starting: spec.Mode, pick: pick), cancellationToken);
    }

    /// <summary>
    /// Cancels the session's goal (G2): <c>goal.abandoned</c> with <paramref name="reason"/>, or "cancelled by the user".
    /// Runs between turns, as everything the actor does: no turn follows the one that runs, which is stopped (plan revision 171).
    /// </summary>
    /// <exception cref="Ag1Exception">There is no goal that has not ended, or it waits for the user's review.</exception>
    public async Task CancelGoalAsync(string? reason, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _cancelsAsked);
        Volatile.Write(ref _stopping, (int)GoalSayWords.Stopping.Cancel);
        try
        {
            if (_journal.Record.ActiveGoal is { Phase: not GoalPhase.ReviewRequired })
            {
                CancelTurn();
            }

            await PostAsync(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                await _journal.AppendAsync(GoalDriver.Abandoning(_journal.Record, reason)).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }
        finally
        {
            if (Interlocked.Decrement(ref _cancelsAsked) == 0)
            {
                Volatile.Write(ref _stopping, (int)GoalSayWords.Stopping.None);
            }
        }
    }

    /// <summary>
    /// Answers the review of the session's goal (plan revision 46, design notes T3, R6,
    /// R7): the owner is asked by <paramref name="ask"/> the question built from the journal's records, and the approval
    /// it returns is spent with <c>goal.review_accepted</c> or <c>goal.review_returned</c> in one batch. A denial is
    /// <paramref name="ask"/>'s exception, and changes nothing. A returned goal is continued by the session's next turn.
    /// </summary>
    /// <exception cref="Ag1Exception">No goal of the session waits for a review, or the owner did not approve.</exception>
    public Task<(GoalId Goal, GoalPhase Phase)> AnswerReviewAsync(bool accept, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) => PostAsync(async () =>
    {
        (GoalId goal, OwnerQuestion question) = await GoalReviews.QuestionAsync(_journal.Record, _ports, accept, cancellationToken).ConfigureAwait(false);
        ControlConsumption granted = await ask(question, cancellationToken).ConfigureAwait(false);
        await _journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), accept ? new GoalReviewAccepted(goal) : new GoalReviewReturned(goal)).ConfigureAwait(false);
        return (goal, accept ? GoalPhase.Completed : GoalPhase.Executing);
    });

    /// <summary>
    /// Resumes the session's stalled goal (plan revision 47, design notes B9): the owner is
    /// asked by <paramref name="ask"/>, and the approval is spent with <c>goal.resumed</c> in one batch. A denial is
    /// <paramref name="ask"/>'s exception, and changes nothing.
    /// </summary>
    /// <exception cref="Ag1Exception">No goal is stalled, the journal would not let it resume, or the owner did not approve.</exception>
    public Task<GoalId> ResumeGoalAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) => ResumeGoalAsync(ask, limits: null, cancellationToken);

    /// <summary>
    /// Resumes the session's stalled or paused goal as <see cref="ResumeGoalAsync(Func{OwnerQuestion, CancellationToken, Task{ControlConsumption}}, CancellationToken)"/>
    /// does, under new <paramref name="limits"/> when they are given, its spend kept (row D-P8-115): the approval is spent with
    /// <c>goal.resumed</c> carrying them. <see cref="ContinueGoalAsync(CancellationToken)"/> then starts the turn that carries it on.
    /// </summary>
    /// <exception cref="Ag1Exception">No goal is stalled or paused, the journal would not let it resume, or the owner did not approve.</exception>
    public Task<GoalId> ResumeGoalAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, GoalBudgets? limits, CancellationToken cancellationToken) => PostAsync(async () =>
    {
        (GoalRecord goal, OwnerQuestion question) = StallDecisions.Resume(_journal.Record, _ports.Time, limits);
        ControlConsumption granted = await ask(question, cancellationToken).ConfigureAwait(false);
        await _journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), new GoalResumed(goal.Id, limits)).ConfigureAwait(false);
        return goal.Id;
    });

    /// <summary>
    /// Pauses the session's goal (the owner, 2026-12-05, row D-P8-115): its running turn is stopped at once, as a cancel stops it, no turn
    /// follows, and <c>goal.paused</c> keeps it exactly where it is until the owner resumes or cancels it. A restart leaves it paused.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: there is no goal that works and can be paused.</exception>
    public async Task<GoalId> PauseGoalAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _cancelsAsked);
        Interlocked.CompareExchange(ref _stopping, (int)GoalSayWords.Stopping.Pause, (int)GoalSayWords.Stopping.None);
        try
        {
            if (_journal.Record.ActiveGoal is { Phase: GoalPhase.Executing or GoalPhase.Verifying })
            {
                CancelTurn();
            }

            return await PostAsync(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                GoalRecord goal = _journal.Record.ActiveGoal is { Phase: GoalPhase.Executing or GoalPhase.Verifying } working
                    ? working
                    : throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, _journal.Record.ActiveGoal is { } other
                        ? $"Goal {other.Id} is {Execution.CognitionJson.Word(other.Phase)}; only a goal that works or checks its work is paused."
                        : $"Session {SessionId} has no goal to pause.");
                await _journal.AppendAsync(new GoalPaused(goal.Id)).ConfigureAwait(false);
                return goal.Id;
            }).ConfigureAwait(false);
        }
        finally
        {
            if (Interlocked.Decrement(ref _cancelsAsked) == 0)
            {
                Volatile.Write(ref _stopping, (int)GoalSayWords.Stopping.None);
            }
        }
    }

    /// <summary>
    /// Checks, on the session's serialized state, that an explicit harness continuation may start. The Host uses this
    /// before it acknowledges a detached continuation request, so a session whose goal already ended cannot be reported
    /// as running again.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: there is no goal to carry on.</exception>
    public Task EnsureGoalCanContinueAsync(CancellationToken cancellationToken) => PostAsync(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = GoalToContinue();
        return Task.FromResult(true);
    });

    /// <summary>
    /// The turn that carries the session's goal on after a resume, and those that follow it, as the driver runs them (row D-P8-115): its
    /// prompt is the harness's continuation. Nothing runs when continuing is off or the goal does not work.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: there is no goal to carry on.</exception>
    public Task<TurnResult> ContinueGoalAsync(CancellationToken cancellationToken) => ContinueGoalAsync(said: null, cancellationToken);

    /// <summary>
    /// As <see cref="ContinueGoalAsync(CancellationToken)"/>, with the owner's message <paramref name="said"/> (2026-12-11, <c>--say</c> of a
    /// resume or a continue) as the first turn of the chain, in the owner's words, and the harness's continuation after it. The message is
    /// refused, not given, when the goal cannot be carried on.
    /// </summary>
    public Task<TurnResult> ContinueGoalAsync(OwnerMessage? said, CancellationToken cancellationToken) => PostAsync(async () =>
    {
        GoalRecord goal;
        try
        {
            goal = GoalToContinue();
        }
        catch (Ag1Exception refused)
        {
            said?.Refuse(GoalSayWords.NotCarried(_journal.Record, said.Text) ?? refused.Message);
            throw;
        }

        // A message whose sender went away before the chain began is not given: the harness's continuation starts the chain instead.
        if (said is { Given.IsCanceled: false })
        {
            return await FollowAsync(SayTurnAsync(said, cancellationToken), cancellationToken, ownerFirst: true).ConfigureAwait(false);
        }

        string prompt = goal.Phase == GoalPhase.Planning ? GoalDriver.Planning(goal) : GoalDriver.Prompt(goal, BudgetGate.Elapsed(goal, _ports.Time), _journal.Record.Shelf, cognition: _journal.Record.Cognition);
        return await FollowAsync(RunTurnAsync(prompt, beforeModel: null, cancellationToken, continuesGoal: true), cancellationToken).ConfigureAwait(false);
    });

    /// <summary>A message of the owner's for a goal (2026-12-11), made for the first turn of a chain about to start: it is not queued.</summary>
    public OwnerMessage Message(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _words.Single(GoalSayWords.Valid(text));
    }

    /// <summary>
    /// The owner's message to the session's goal while the harness carries it on (2026-12-11, <c>goal.say</c>): queued in memory, it is the
    /// start of the goal's next turn as the owner's words, and the chain goes on after it. Completes with the id of the turn that carries it
    /// once that turn has started. Refused at once when nothing carries the goal on now, saying what to do; refused when the chain ends
    /// first, saying what happened; withdrawn when <paramref name="cancellationToken"/> is cancelled first.
    /// </summary>
    /// <exception cref="Ag1Exception">The message was not given to the model: the words say why and what to do.</exception>
    public async Task<TurnId> SayToGoalAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        string said = GoalSayWords.Valid(text);
        OwnerMessage message = (_journal.Record.ActiveGoal is not null ? _words.Queue(said) : null)
            ?? throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, GoalSayWords.NotCarried(_journal.Record, said) ?? GoalSayWords.NothingCarries(_journal.Record, said));
        using CancellationTokenRegistration withdraw = cancellationToken.Register(static state => ((OwnerMessage)state!).Withdraw(), message);
        return await message.Given.ConfigureAwait(false);
    }

    /// <summary>The turn of the owner's message <paramref name="message"/>: told when it has started, refused when it never does.</summary>
    private async Task<TurnResult> SayTurnAsync(OwnerMessage message, CancellationToken cancellationToken)
    {
        try
        {
            TurnResult ended = await RunTurnAsync(message.Text, beforeModel: null, cancellationToken, chained: true, started: message.Started).ConfigureAwait(false);
            message.Refuse(GoalSayWords.NotStarted(SessionId, message.Text, $"it ended {ended.Outcome} before it started"));
            return ended;
        }
        catch (Exception refused) when (refused is Ag1Exception or OperationCanceledException)
        {
            message.Refuse(GoalSayWords.NotStarted(SessionId, message.Text, refused.Message));
            throw;
        }
    }

    private GoalRecord GoalToContinue() =>
        _options.ContinueGoals && GoalDriver.Carries(_journal.Record.ActiveGoal)
            ? _journal.Record.ActiveGoal!
            : throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Session {SessionId} has no goal at work for the harness to carry on.");

    /// <summary>
    /// Reviews the goal's unresolved reservations (B10): asked by <paramref name="ask"/>, the approval spent with
    /// <c>budget.reviewed</c> in one batch. They stay charged in full. Returns how many were reviewed.
    /// </summary>
    /// <exception cref="Ag1Exception">There is nothing to review, or the owner did not approve.</exception>
    public Task<(GoalId Goal, int Reviewed)> ResolveBudgetAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) => PostAsync(async () =>
    {
        (GoalRecord goal, IReadOnlyList<ReservationId> reviewed, OwnerQuestion question) = StallDecisions.Resolve(_journal.Record);
        ControlConsumption granted = await ask(question, cancellationToken).ConfigureAwait(false);
        await _journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), new BudgetReviewed(reviewed)).ConfigureAwait(false);
        return (goal.Id, reviewed.Count);
    });

    /// <summary>
    /// Undoes one write or edit of the session (P4.4 contract 18; plan revision 50, U1 to U7): refused before anybody is
    /// asked when it cannot be undone, asked of the owner by <paramref name="ask"/>, restored by an operation the policy
    /// decides, and the outcome spent with the approval. Returns <c>undo.completed</c> or <c>undo.not_applied</c>.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.UndoNotPossible"/>, nothing asked or changed; or the owner did not approve.</exception>
    public Task<EventPayload> UndoAsync(OperationId operation, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) =>
        PostAsync(() => Undo.UndoRun.StartAsync(_journal, _ports, _options, _presenter, operation, ask, cancellationToken));

    /// <summary>The end of <paramref name="first"/> and of the turns that carry its session's goal on after it (plan revision 171, row D-P8-93).</summary>
    /// <remarks>
    /// While it runs the owner's messages to the goal are taken (2026-12-11, <c>goal.say</c>): each starts the next turn the driver would
    /// start, in order. When it ends, every message still waiting is refused with what happened, and none is queued until the next chain.
    /// </remarks>
    private async Task<TurnResult> FollowAsync(Task<TurnResult> first, CancellationToken cancellationToken, bool ownerFirst = false)
    {
        _words.Begin();
        TurnResult? last = null;
        try
        {
            last = await GoalDriver.FollowAsync(
                first,
                () => _journal.Record,
                () => _options.ContinueGoals && Volatile.Read(ref _cancelsAsked) == 0,
                prompt => RunTurnAsync(prompt, beforeModel: null, cancellationToken, continuesGoal: true),
                () => _words.Take() is { } message ? () => SayTurnAsync(message, cancellationToken) : null,
                _ports.Time,
                cancellationToken,
                ownerFirst).ConfigureAwait(false);
            return last;
        }
        finally
        {
            _words.End(() => GoalSayWords.EndedFirst(_journal.Record, last, (GoalSayWords.Stopping)Volatile.Read(ref _stopping), _options.ContinueGoals));
        }
    }

    private async Task<TurnResult> RunTurnAsync(string prompt, Func<ExecutionScope, OperationExecutor, CancellationToken, Task>? beforeModel, CancellationToken cancellationToken, bool continuesGoal = false, Contracts.Events.GoalMode? starting = null, OfferPick? pick = null, bool chained = false, Action<TurnId>? started = null)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token, cancellationToken);

        // A prompt that was given up, or that was still waiting when the actor stopped, starts no turn.
        turn.Token.ThrowIfCancellationRequested();
        Volatile.Write(ref _turn, turn);
        if ((continuesGoal || chained) && Volatile.Read(ref _cancelsAsked) > 0)
        {
            // A cancel or a pause asked between the driver's look and this turn's start stops it before it asks anything (row D-P8-115).
            await turn.CancelAsync().ConfigureAwait(false);
        }

        var watch = new PolicyWatch();
        Volatile.Write(ref _watch, watch);
        try
        {
            await ReconfigureAsync(turn.Token).ConfigureAwait(false);

            // The tools the model is shown follow the session's goal (row D-P8-102): a change rebuilds the history under the new list,
            // between turns, as a change of model does.
            IReadOnlySet<string> hidden = ShownTools.Hidden(_journal.Record, _options, starting);
            if (!ShownTools.Same(hidden, _assembler.Hidden))
            {
                await RebuildAsync(_assembler.Cold, turn.Token, hidden).ConfigureAwait(false);
            }

            var runner = new TurnRunner(_journal, _ports, _options, _presenter, _assembler, _results, _observer, watch, _jobStops) { ContinuesGoal = continuesGoal, Pick = pick, Started = started };
            TurnResult result = await runner.RunAsync(prompt, turn.Token, beforeModel).ConfigureAwait(false);
            if (result.Outcome == TurnOutcome.Failed)
            {
                // A turn that failed part-way may have left the history in memory short of what the journal holds.
                await RebuildAsync(_assembler.Cold, CancellationToken.None).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            Volatile.Write(ref _turn, null);
            Volatile.Write(ref _watch, null);
        }
    }

    /// <summary>
    /// Tells the running turn, outside the mailbox, that <paramref name="current"/> committed (design spec §7.6;
    /// revision 19, S-P3-24). Completes with the number of approvals the turn voided, once that is journaled; a
    /// session without a running turn takes the policy in when it admits its next turn.
    /// </summary>
    public Task<int> PolicyChangedAsync(Ag1.Domain.Policy.PolicyDocument current) =>
        Volatile.Read(ref _watch)?.SignalAsync(current) ?? Task.FromResult(0);

    /// <summary>Cancels the turn that is running, if one is. It ends as cancelled and the session stays usable.</summary>
    public void CancelTurn()
    {
        try
        {
            Volatile.Read(ref _turn)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The turn ended between the look and the cancel.
        }
    }

    /// <summary>
    /// Resumes a suspended session on the user's explicit command (§7.4), looking up interrupted file changes first so that the model's
    /// next request says for each whether it was applied. An active session, as one a restart found idle is (revision 145), records nothing.
    /// </summary>
    public Task ResumeAsync(CancellationToken cancellationToken) => PostAsync(async () =>
    {
        if (_journal.Record.State != Domain.StateMachines.SessionState.Active)
        {
            await _journal.AppendAsync(new SessionResumed()).ConfigureAwait(false);
            if (await InterruptedChanges.ResolveAsync(_journal, _ports, _options, _presenter, _changes, _results, cancellationToken).ConfigureAwait(false))
            {
                await RebuildAsync(_assembler.Cold, CancellationToken.None).ConfigureAwait(false);
            }
        }

        return true;
    });

    /// <summary>Closes the session. A closed session takes nothing more.</summary>
    public Task CloseAsync() => PostAsync(async () =>
    {
        await _journal.AppendAsync(new SessionClosed()).ConfigureAwait(false);
        return true;
    });

    /// <summary>
    /// Stops the actor: the running turn is cancelled and journaled as such, and a prompt that is still queued
    /// ends as cancelled without starting a turn. Stopping twice is stopping once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            await _loop.ConfigureAwait(false);
            return;
        }

        _mailbox.Writer.TryComplete();
        await _closing.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _closing.Dispose();
    }

    /// <summary>The mailbox's record of the owner's stops (C39), between turns; nothing it meets escapes into the mailbox's loop.</summary>
    private async Task RecordStopsAsync()
    {
        await ReloadIfStaleAsync().ConfigureAwait(false);
        await _jobStops.RecordBetweenTurnsAsync(_journal, _ports, _options, _presenter, _closing.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Before the mailbox's next item: a record that missed an event the journal accepted is dropped and loaded again from the
    /// journal, with the history built on it, as after a restart (audit 2026-12-02, part 6), so memory never drifts from the journal.
    /// </summary>
    private async Task ReloadIfStaleAsync()
    {
        if (_journal.Stale)
        {
            await _journal.ReloadAsync(CancellationToken.None).ConfigureAwait(false);
            _results = new ToolResultResolver(_journal.Record, _ports.Catalog, _ports.Blobs) { Shelf = () => _options.Skills };
            await RebuildAsync(_assembler.Cold, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Takes in the options the Host gives the next turn, between turns (audit 2026-12-02, P1, P9): another model, effort or window
    /// rebuilds the history under them, so that the next compile is under the new configuration key and journaled as a rebase.
    /// </summary>
    private async Task ReconfigureAsync(CancellationToken cancellationToken)
    {
        KernelOptions next = _ports.Configuration is { } configuration ? await configuration.OptionsAsync(SessionId, cancellationToken).ConfigureAwait(false) : _options;
        if (next != _options)
        {
            _options = next;
            await RebuildAsync(_assembler.Cold, cancellationToken).ConfigureAwait(false);
        }
    }

    private ContextAssembler NewAssembler(bool cold, IReadOnlySet<string>? hidden = null) =>
        new(_journal.Record, _ports.Catalog, _ports.Ids, _options, cold, hidden ?? ShownTools.Hidden(_journal.Record, _options));

    private async Task RebuildAsync(bool cold, CancellationToken cancellationToken, IReadOnlySet<string>? hidden = null)
    {
        ContextAssembler assembler = NewAssembler(cold, hidden);
        _changes = await HistoryBuilder.RebuildAsync(_journal.Record, assembler, _results, _ports, _options.Renderer, cancellationToken).ConfigureAwait(false);
        await Context.Compaction.Compactor.LoadAsync(_journal.Record, assembler, _ports.Blobs, cancellationToken).ConfigureAwait(false);
        _assembler = assembler;
    }

    /// <summary>Queues work for the session's task and returns its result. The queue is bounded: a full one makes the caller wait.</summary>
    private async Task<T> PostAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _mailbox.Writer.WriteAsync(async () =>
            {
                // Whatever the work ends with, thrown at once or later, is the caller's result (audit 2026-12-02 K5).
                Task<T> running = Unexpected.Start(async () =>
                {
                    await ReloadIfStaleAsync().ConfigureAwait(false);
                    return await work().ConfigureAwait(false);
                });
                await Task.WhenAny(running).ConfigureAwait(false);
                done.SetFromTask(running);
            }).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw new ObjectDisposedException(nameof(SessionActor), $"The actor of session {SessionId} has stopped.");
        }

        return await done.Task.ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        await foreach (Func<Task> item in _mailbox.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await item().ConfigureAwait(false);
            }
            catch (Exception defect) when (!Unexpected.IsFatal(defect))
            {
                // One item's defect ends that item and not the actor: the mailbox goes on to the next (audit 2026-12-02 K5).
            }
        }
    }
}
