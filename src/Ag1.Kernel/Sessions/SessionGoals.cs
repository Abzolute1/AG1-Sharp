using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// Starts and continues goals, including review, budget changes and owner messages. A stop is signalled
/// before posting the journal change so a chained turn cannot slip past an outstanding pause or cancel.
/// </summary>
internal sealed class SessionGoals(ISessionGoalHost session)
{
    private readonly OwnerWords _words = new();
    private int _cancelsAsked;
    private int _stopping;

    public bool IsStopping => Volatile.Read(ref _cancelsAsked) > 0;

    public Task<TurnResult> PromptAsync(string prompt, OfferPick? pick, CancellationToken cancellationToken, Contracts.Model.ImageTool? images = null) =>
        session.PostAsync(() => PlanOffer.Answer(session.Journal.Record.Offers, prompt, pick) is { } answered
            // A skill the goal started with /name is not placed again: the offer's turn holds it, and the model is given that turn (2026-12-11).
            ? StartGoalTurnAsync(answered.Spec, offers: false, answered.Pick, cancellationToken)
            : FollowAsync(session.RunTurnAsync(prompt, beforeModel: null, cancellationToken, pick: pick, images: images), cancellationToken));

    public Task<TurnResult> StartGoalAsync(GoalSpec spec, bool owner, CancellationToken cancellationToken) => session.PostAsync(async () =>
    {
        if (session.Journal.Record.ActiveGoal is { } active)
        {
            throw new Ag1Exception(ErrorCodes.GoalInProgress, $"Session {session.SessionId} pursues goal {active.Id}, which is {active.Phase}; a session pursues one goal at a time. Cancel it first.");
        }

        // The default follows what the goal costs on the model this turn will ask (row D-P8-115).
        await session.ReconfigureAsync(cancellationToken).ConfigureAwait(false);
        bool? priced = GoalSpec.Priced(session.Options);
        if (!owner && priced == true && spec.Budgets is { AnyUnlimited: true })
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "A goal with no limit on a model that is paid for is the owner's to start. Start it from the desktop app, or from ag1s at a console whose input and output are not redirected, or give it limits.");
        }

        spec = spec.WithDefault(priced);
        spec.Validate();
        return await StartGoalTurnAsync(spec, owner && spec.Mode == GoalMode.Direct && !spec.NoPlanOffer && session.Options.OffersPlanFirst?.Invoke() == true, pick: null, cancellationToken).ConfigureAwait(false);
    });

    /// <summary>The turn that starts <paramref name="spec"/>, or that offers to plan it first when <paramref name="offers"/> and it is large.</summary>
    private Task<TurnResult> StartGoalTurnAsync(GoalSpec spec, bool offers, OfferPick? pick, CancellationToken cancellationToken)
    {
        return FollowAsync(session.RunTurnAsync(spec.Opening(), async (scope, executor, stop) => await new GoalStarter(scope, executor).StartAsync(spec, stop, offers ? await PlanOffer.OfferOrReadAsync(spec, scope, executor, stop).ConfigureAwait(false) : null).ConfigureAwait(false), cancellationToken, starting: spec.Mode, pick: pick), cancellationToken);
    }

    public async Task CancelGoalAsync(string? reason, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _cancelsAsked);
        Volatile.Write(ref _stopping, (int)GoalSayWords.Stopping.Cancel);
        try
        {
            if (session.Journal.Record.ActiveGoal is { Phase: not GoalPhase.ReviewRequired })
            {
                session.CancelTurn();
            }

            await session.PostAsync(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                await session.Journal.AppendAsync(GoalDriver.Abandoning(session.Journal.Record, reason)).ConfigureAwait(false);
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

    public Task<(GoalId Goal, GoalPhase Phase)> AnswerReviewAsync(bool accept, Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) => session.PostAsync(async () =>
    {
        (GoalId goal, OwnerQuestion question) = await GoalReviews.QuestionAsync(session.Journal.Record, session.Ports, accept, cancellationToken).ConfigureAwait(false);
        ControlConsumption granted = await ask(question, cancellationToken).ConfigureAwait(false);
        await session.Journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), accept ? new GoalReviewAccepted(goal) : new GoalReviewReturned(goal)).ConfigureAwait(false);
        return (goal, accept ? GoalPhase.Completed : GoalPhase.Executing);
    });

    public Task<GoalId> ResumeGoalAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, GoalBudgets? limits, CancellationToken cancellationToken) => session.PostAsync(async () =>
    {
        (GoalRecord goal, OwnerQuestion question) = StallDecisions.Resume(session.Journal.Record, session.Ports.Time, limits);
        ControlConsumption granted = await ask(question, cancellationToken).ConfigureAwait(false);
        await session.Journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), new GoalResumed(goal.Id, limits)).ConfigureAwait(false);
        return goal.Id;
    });

    public async Task<GoalId> PauseGoalAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _cancelsAsked);
        Interlocked.CompareExchange(ref _stopping, (int)GoalSayWords.Stopping.Pause, (int)GoalSayWords.Stopping.None);
        try
        {
            if (session.Journal.Record.ActiveGoal is { Phase: GoalPhase.Executing or GoalPhase.Verifying })
            {
                session.CancelTurn();
            }

            return await session.PostAsync(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                GoalRecord goal = session.Journal.Record.ActiveGoal is { Phase: GoalPhase.Executing or GoalPhase.Verifying } working
                    ? working
                    : throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, session.Journal.Record.ActiveGoal is { } other
                        ? $"Goal {other.Id} is {Execution.CognitionJson.Word(other.Phase)}; only a goal that works or checks its work is paused."
                        : $"Session {session.SessionId} has no goal to pause.");
                await session.Journal.AppendAsync(new GoalPaused(goal.Id)).ConfigureAwait(false);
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

    public Task EnsureGoalCanContinueAsync(CancellationToken cancellationToken) => session.PostAsync(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = GoalToContinue();
        return Task.FromResult(true);
    });

    public Task<TurnResult> ContinueGoalAsync(OwnerMessage? said, CancellationToken cancellationToken) => session.PostAsync(async () =>
    {
        GoalRecord goal;
        try
        {
            goal = GoalToContinue();
        }
        catch (Ag1Exception refused)
        {
            said?.Refuse(GoalSayWords.NotCarried(session.Journal.Record, said.Text) ?? refused.Message);
            throw;
        }

        // A message whose sender went away before the chain began is not given: the harness's continuation starts the chain instead.
        if (said is { Given.IsCanceled: false })
        {
            return await FollowAsync(SayTurnAsync(said, cancellationToken), cancellationToken, ownerFirst: true).ConfigureAwait(false);
        }

        string prompt = goal.Phase == GoalPhase.Planning ? GoalDriver.Planning(goal) : GoalDriver.Prompt(goal, BudgetGate.Elapsed(goal, session.Ports.Time), session.Journal.Record.Shelf, cognition: session.Journal.Record.Cognition);
        return await FollowAsync(session.RunTurnAsync(prompt, beforeModel: null, cancellationToken, continuesGoal: true), cancellationToken).ConfigureAwait(false);
    });

    public OwnerMessage Message(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _words.Single(GoalSayWords.Valid(text));
    }

    public async Task<TurnId> SayToGoalAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        string said = GoalSayWords.Valid(text);
        OwnerMessage message = (session.Journal.Record.ActiveGoal is not null ? _words.Queue(said) : null)
            ?? throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, GoalSayWords.NotCarried(session.Journal.Record, said) ?? GoalSayWords.NothingCarries(session.Journal.Record, said));
        using CancellationTokenRegistration withdraw = cancellationToken.Register(static state => ((OwnerMessage)state!).Withdraw(), message);
        return await message.Given.ConfigureAwait(false);
    }

    /// <summary>The turn of the owner's message <paramref name="message"/>: told when it has started, refused when it never does.</summary>
    private async Task<TurnResult> SayTurnAsync(OwnerMessage message, CancellationToken cancellationToken)
    {
        try
        {
            TurnResult ended = await session.RunTurnAsync(message.Text, beforeModel: null, cancellationToken, chained: true, started: message.Started).ConfigureAwait(false);
            message.Refuse(GoalSayWords.NotStarted(session.SessionId, message.Text, $"it ended {ended.Outcome} before it started"));
            return ended;
        }
        catch (Exception refused) when (refused is Ag1Exception or OperationCanceledException)
        {
            message.Refuse(GoalSayWords.NotStarted(session.SessionId, message.Text, refused.Message));
            throw;
        }
    }

    private GoalRecord GoalToContinue() =>
        session.Options.ContinueGoals && GoalDriver.Carries(session.Journal.Record.ActiveGoal)
            ? session.Journal.Record.ActiveGoal!
            : throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Session {session.SessionId} has no goal at work for the harness to carry on.");

    public Task<(GoalId Goal, int Reviewed)> ResolveBudgetAsync(Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> ask, CancellationToken cancellationToken) => session.PostAsync(async () =>
    {
        (GoalRecord goal, IReadOnlyList<ReservationId> reviewed, OwnerQuestion question) = StallDecisions.Resolve(session.Journal.Record);
        ControlConsumption granted = await ask(question, cancellationToken).ConfigureAwait(false);
        await session.Journal.AppendAsync(new ApprovalControlConsumed(granted.ApprovalId, granted.ActionDigest), new BudgetReviewed(reviewed)).ConfigureAwait(false);
        return (goal.Id, reviewed.Count);
    });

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
                () => session.Journal.Record,
                () => session.Options.ContinueGoals && !IsStopping,
                prompt => session.RunTurnAsync(prompt, beforeModel: null, cancellationToken, continuesGoal: true),
                () => _words.Take() is { } message ? () => SayTurnAsync(message, cancellationToken) : null,
                session.Ports.Time,
                cancellationToken,
                ownerFirst,
                async pause => { await session.Journal.AppendAsync(pause).ConfigureAwait(false); }).ConfigureAwait(false);
            return last;
        }
        finally
        {
            _words.End(() => GoalSayWords.EndedFirst(session.Journal.Record, last, (GoalSayWords.Stopping)Volatile.Read(ref _stopping), session.Options.ContinueGoals));
        }
    }
}
