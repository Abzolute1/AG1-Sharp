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
public sealed class SessionActor : IAsyncDisposable, ISessionGoalHost
{
    private readonly SessionMailbox _mailbox;
    private readonly KernelPorts _ports;
    private KernelOptions _options;
    private readonly IApprovalPresenter _presenter;
    private readonly ISessionObserver? _observer;
    private readonly SessionJournal _journal;
    private ToolResultResolver _results;
    private readonly OwnerJobStops _jobStops = new();
    private readonly SessionGoals _goals;
    private ContextAssembler _assembler;
    private List<FileChangeCall> _changes = [];
    private CancellationTokenSource? _turn;
    private TurnSteering? _steering;
    private PolicyWatch? _watch;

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
        _goals = new SessionGoals(this);
        _mailbox = new SessionMailbox(SessionId, ReloadIfStaleAsync);
    }

    /// <summary>Runs an image-only turn in the same mailbox as chat messages. Only the finished image is journaled.</summary>
    public Task<TurnId> CreateImageAsync(
        string prompt,
        bool edited,
        Func<CancellationToken, Task<(ReadOnlyMemory<byte> Png, int Width, int Height)>> draw,
        CancellationToken cancellationToken) =>
        SessionImages.CreateAsync(_mailbox, _journal, _ports, stop => Volatile.Write(ref _turn, stop), prompt, edited, draw, cancellationToken);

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
    public Task<SessionSummary> DescribeAsync() => _mailbox.PostAsync(() =>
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
        _goals.PromptAsync(prompt, pick, cancellationToken);

    /// <summary>One owner message, with a verified upload, an optional renderer for its first model request, or both.</summary>
    public Task<TurnResult> PromptWithImagesAsync(string prompt, Contracts.Model.ImageTool? images, CancellationToken cancellationToken, Domain.Primitives.Sha256Digest? upload = null) =>
        _goals.PromptAsync(prompt, pick: null, cancellationToken, new TurnPictures(images, upload));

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
        _mailbox.TryNotify(RecordStopsAsync);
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
    public Task<TurnResult> StartGoalAsync(GoalSpec spec, bool owner, CancellationToken cancellationToken) =>
        _goals.StartGoalAsync(spec, owner, cancellationToken);

    /// <summary>
    /// Cancels the session's goal (G2): <c>goal.abandoned</c> with <paramref name="reason"/>, or "cancelled by the user".
    /// Runs between turns, as everything the actor does: no turn follows the one that runs, which is stopped (plan revision 171).
    /// </summary>
    /// <exception cref="Ag1Exception">There is no goal that has not ended, or it waits for the user's review.</exception>
    public Task CancelGoalAsync(string? reason, CancellationToken cancellationToken) =>
        _goals.CancelGoalAsync(reason, cancellationToken);

    /// <summary>
    /// Answers the review of the session's goal (plan revision 46, design notes T3, R6,
    /// R7): the owner is asked by <paramref name="ask"/> the question built from the journal's records, and the approval
    /// it returns is spent with <c>goal.review_accepted</c> or <c>goal.review_returned</c> in one batch. A denial is
    /// <paramref name="ask"/>'s exception, and changes nothing. A returned goal is continued by the session's next turn.
    /// </summary>
    /// <exception cref="Ag1Exception">No goal of the session waits for a review, or the owner did not approve.</exception>
    public Task<(GoalId Goal, GoalPhase Phase)> AnswerReviewAsync(bool accept, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) =>
        _goals.AnswerReviewAsync(accept, ask, cancellationToken);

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
    public Task<GoalId> ResumeGoalAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, GoalBudgets? limits, CancellationToken cancellationToken) =>
        _goals.ResumeGoalAsync(ask, limits, cancellationToken);

    /// <summary>
    /// Pauses the session's goal (the owner, 2026-12-05, row D-P8-115): its running turn is stopped at once, as a cancel stops it, no turn
    /// follows, and <c>goal.paused</c> keeps it exactly where it is until the owner resumes or cancels it. A restart leaves it paused.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: there is no goal that works and can be paused.</exception>
    public Task<GoalId> PauseGoalAsync(CancellationToken cancellationToken) =>
        _goals.PauseGoalAsync(cancellationToken);

    /// <summary>
    /// Checks, on the session's serialized state, that an explicit harness continuation may start. The Host uses this
    /// before it acknowledges a detached continuation request, so a session whose goal already ended cannot be reported
    /// as running again.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: there is no goal to carry on.</exception>
    public Task EnsureGoalCanContinueAsync(CancellationToken cancellationToken) =>
        _goals.EnsureGoalCanContinueAsync(cancellationToken);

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
    public Task<TurnResult> ContinueGoalAsync(OwnerMessage? said, CancellationToken cancellationToken) =>
        _goals.ContinueGoalAsync(said, cancellationToken);

    /// <summary>A message of the owner's for a goal (2026-12-11), made for the first turn of a chain about to start: it is not queued.</summary>
    public OwnerMessage Message(string text) =>
        _goals.Message(text);

    /// <summary>
    /// The owner's message to the session's goal while the harness carries it on (2026-12-11, <c>goal.say</c>): queued in memory, it is the
    /// start of the goal's next turn as the owner's words, and the chain goes on after it. Completes with the id of the turn that carries it
    /// once that turn has started. Refused at once when nothing carries the goal on now, saying what to do; refused when the chain ends
    /// first, saying what happened; withdrawn when <paramref name="cancellationToken"/> is cancelled first.
    /// </summary>
    /// <exception cref="Ag1Exception">The message was not given to the model: the words say why and what to do.</exception>
    public Task<TurnId> SayToGoalAsync(string text, CancellationToken cancellationToken) =>
        _goals.SayToGoalAsync(text, cancellationToken);

    /// <summary>
    /// Reviews the goal's unresolved reservations (B10): asked by <paramref name="ask"/>, the approval spent with
    /// <c>budget.reviewed</c> in one batch. They stay charged in full. Returns how many were reviewed.
    /// </summary>
    /// <exception cref="Ag1Exception">There is nothing to review, or the owner did not approve.</exception>
    public Task<(GoalId Goal, int Reviewed)> ResolveBudgetAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) =>
        _goals.ResolveBudgetAsync(ask, cancellationToken);

    /// <summary>
    /// Undoes one write or edit of the session (P4.4 contract 18; plan revision 50, U1 to U7): refused before anybody is
    /// asked when it cannot be undone, asked of the owner by <paramref name="ask"/>, restored by an operation the policy
    /// decides, and the outcome spent with the approval. Returns <c>undo.completed</c> or <c>undo.not_applied</c>.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.UndoNotPossible"/>, nothing asked or changed; or the owner did not approve.</exception>
    public Task<EventPayload> UndoAsync(OperationId operation, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) =>
        _mailbox.PostAsync(() => Undo.UndoRun.StartAsync(_journal, _ports, _options, _presenter, operation, ask, cancellationToken));

    KernelOptions ISessionGoalHost.Options => _options;
    KernelPorts ISessionGoalHost.Ports => _ports;
    SessionJournal ISessionGoalHost.Journal => _journal;

    Task<T> ISessionGoalHost.PostAsync<T>(Func<Task<T>> work) => _mailbox.PostAsync(work);

    Task ISessionGoalHost.ReconfigureAsync(CancellationToken cancellationToken) => ReconfigureAsync(cancellationToken);

    async Task<TurnResult> ISessionGoalHost.RunTurnAsync(string prompt, Func<ExecutionScope, OperationExecutor, CancellationToken, Task>? beforeModel, CancellationToken cancellationToken, bool continuesGoal, Contracts.Events.GoalMode? starting, OfferPick? pick, bool chained, Action<TurnId>? started, TurnPictures pictures)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(_mailbox.Closing, cancellationToken);

        // A prompt that was given up, or that was still waiting when the actor stopped, starts no turn.
        turn.Token.ThrowIfCancellationRequested();
        Volatile.Write(ref _turn, turn);
        if ((continuesGoal || chained) && _goals.IsStopping)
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

            var runner = new TurnRunner(_journal, _ports, _options, _presenter, _assembler, _results, _observer, watch, _jobStops) { ContinuesGoal = continuesGoal, Pick = pick, Started = started, Pictures = pictures };
            Volatile.Write(ref _steering, runner.Steering);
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
            Interlocked.Exchange(ref _steering, null)?.Close();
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

    /// <summary>Offers an update to this exact turn without waiting behind it in the mailbox. True only after recording.</summary>
    public Task<bool> SteerAsync(TurnId turn, string text, CancellationToken cancellationToken) =>
        Volatile.Read(ref _steering)?.SendAsync(turn, text, cancellationToken) ?? Task.FromResult(false);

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
    public Task ResumeAsync(CancellationToken cancellationToken) => _mailbox.PostAsync(async () =>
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
    public Task CloseAsync() => _mailbox.PostAsync(async () =>
    {
        await _journal.AppendAsync(new SessionClosed()).ConfigureAwait(false);
        return true;
    });

    /// <summary>
    /// Stops the actor: the running turn is cancelled and journaled as such, and a prompt that is still queued
    /// ends as cancelled without starting a turn. Stopping twice is stopping once.
    /// </summary>
    public ValueTask DisposeAsync() => _mailbox.DisposeAsync();

    /// <summary>The mailbox's record of the owner's stops (C39), between turns; nothing it meets escapes into the mailbox's loop.</summary>
    private async Task RecordStopsAsync()
    {
        await ReloadIfStaleAsync().ConfigureAwait(false);
        await _jobStops.RecordBetweenTurnsAsync(_journal, _ports, _options, _presenter, _mailbox.Closing).ConfigureAwait(false);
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
        await Context.Compaction.SummaryCheckpoint.LoadAsync(_journal.Record, assembler, _ports.Blobs, cancellationToken).ConfigureAwait(false);
        _assembler = assembler;
    }
}
