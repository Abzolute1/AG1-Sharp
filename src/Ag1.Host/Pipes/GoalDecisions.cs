using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Host.Control;
using Ag1.Host.Logging;
using Ag1.Host.Sessions;
using Ag1.Journal;
using Ag1.Kernel.Turns;

namespace Ag1.Host.Pipes;

/// <summary>
/// The owner's decisions about a session's goal and its operations (plan revisions 46, 47 and 50): a review, a resumption, an explicit
/// continuation after a stopped turn, the review of unresolved usage, and an undo. Split from <see cref="RequestRouter"/> with no change of meaning.
/// </summary>
internal sealed class GoalDecisions(SessionDirectory sessions, HostControl control, JournalReader reader, HostLog log)
{
    /// <summary>
    /// The owner's decisions about a session's goal: its review (plan revision 46, T3), its resumption and the review of
    /// its unresolved usage (plan revision 47, B9, B10). The owner who sends one is the one asked (revision 46, R6),
    /// shown what the harness computed from the journal.
    /// </summary>
    public async Task<JsonElement> DispatchAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        if (string.Equals(method, UiMethods.GoalReview, StringComparison.Ordinal))
        {
            GoalReviewBody review = IpcBody.Decode<GoalReviewBody>(request.Body);
            bool accept = DecisionOf(review.Decision);
            SessionEntry reviewing = await sessions.LoadAsync(review.SessionId, cancellationToken).ConfigureAwait(false);
            (GoalId reviewed, GoalPhase now) = await reviewing.Actor.AnswerReviewAsync(accept, Asker(from, review.SessionId), cancellationToken).ConfigureAwait(false);
            return IpcBody.Encode(new GoalReviewResultBody(reviewed, now == GoalPhase.Completed ? "completed" : "executing"));
        }

        if (string.Equals(method, UiMethods.OpUndo, StringComparison.Ordinal))
        {
            return IpcBody.Encode(await UndoAsync(from, IpcBody.Decode<OpUndoBody>(request.Body).OperationId, cancellationToken).ConfigureAwait(false));
        }

        if (string.Equals(method, UiMethods.GoalResume, StringComparison.Ordinal) || string.Equals(method, UiMethods.GoalPause, StringComparison.Ordinal))
        {
            return IpcBody.Encode(await PauseOrResumeAsync(from, method, request, cancellationToken).ConfigureAwait(false));
        }

        if (string.Equals(method, UiMethods.GoalContinue, StringComparison.Ordinal))
        {
            GoalContinueBody body = IpcBody.Decode<GoalContinueBody>(request.Body);
            TurnId? carried = await ContinueAsync(from, body.SessionId, body.Say, cancellationToken).ConfigureAwait(false);
            return carried is { } turn ? IpcBody.Encode(new GoalSayResultBody(turn)) : IpcBody.Encode(new EmptyBody());
        }

        if (string.Equals(method, UiMethods.GoalSay, StringComparison.Ordinal))
        {
            GoalSayBody body = IpcBody.Decode<GoalSayBody>(request.Body);
            SessionEntry saying = await sessions.LoadAsync(body.SessionId, cancellationToken).ConfigureAwait(false);
            saying.Presenter.Attach(from);
            return IpcBody.Encode(new GoalSayResultBody(await saying.Actor.SayToGoalAsync(body.Text, cancellationToken).ConfigureAwait(false)));
        }

        SessionId session = IpcBody.Decode<SessionRefBody>(request.Body).SessionId;
        SessionEntry entry = await sessions.LoadAsync(session, cancellationToken).ConfigureAwait(false);
        (GoalId goal, int count) = await entry.Actor.ResolveBudgetAsync(Asker(from, session), cancellationToken).ConfigureAwait(false);
        return IpcBody.Encode(new BudgetResolveResultBody(goal, count));
    }

    /// <summary>
    /// The owner's pause and resume of a session's goal (row D-P8-115). A pause stops the goal's turn at once and keeps it where it is. A
    /// resume, with new limits when the body gives them, is asked of the owner as before; once it is recorded the Host starts the turn that
    /// carries the goal on, which belongs to the session as every turn the Host runs does, and answers at once. A session a restart left
    /// suspended is resumed first: the owner's command on it is the explicit request to go on (7.4).
    /// </summary>
    private async Task<GoalResumeResultBody> PauseOrResumeAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        GoalResumeBody body = IpcBody.Decode<GoalResumeBody>(request.Body);
        SessionEntry entry = await sessions.ResumeAsync(body.SessionId, cancellationToken).ConfigureAwait(false);
        entry.Presenter.Attach(from);
        if (string.Equals(method, UiMethods.GoalPause, StringComparison.Ordinal))
        {
            return body.Say is null
                ? new GoalResumeResultBody(await entry.Actor.PauseGoalAsync(cancellationToken).ConfigureAwait(false))
                : throw new MalformedValueException(ErrorCodes.TextMalformed, "A pause takes no message; give it with the resume: 'ag1s goal resume <session> --say \"<text>\"'.");
        }

        // A message is made before the resume, so that one which cannot be a prompt resumes nothing (2026-12-11).
        GoalBudgets? limits = body.Limits is { } given ? LimitsOf(given) : null;
        Kernel.Goals.OwnerMessage? said = body.Say is { } text ? entry.Actor.Message(text) : null;
        GoalId resumed = await entry.Actor.ResumeGoalAsync(Asker(from, body.SessionId), limits, cancellationToken).ConfigureAwait(false);
        Task<TurnResult> run = sessions.Turns.RunAsync(from, body.SessionId, stop => entry.Actor.ContinueGoalAsync(said, stop), CancellationToken.None);
        ObserveContinuation(body.SessionId, "resuming", run);
        return new GoalResumeResultBody(resumed, said is null ? null : await GivenAsync(said, run, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The turn that carries the owner's message <paramref name="said"/>, the first of the chain <paramref name="run"/>, once it has started
    /// (2026-12-11). The message is refused when the chain ends without starting it, and withdrawn when <paramref name="cancellationToken"/>
    /// is cancelled first (the owner went away): the chain then goes on with the harness's own continuation.
    /// </summary>
    private static async Task<TurnId> GivenAsync(Kernel.Goals.OwnerMessage said, Task<TurnResult> run, CancellationToken cancellationToken)
    {
        _ = run.ContinueWith(
            static (ended, state) => ((Kernel.Goals.OwnerMessage)state!).Refuse($"The goal's turns ended before the message was given to the model, so it was not given{(ended.Exception?.GetBaseException() is { } fault ? ": " + fault.Message : ".")}"),
            said,
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
        using CancellationTokenRegistration withdraw = cancellationToken.Register(static state => ((Kernel.Goals.OwnerMessage)state!).Withdraw(), said);
        return await said.Given.ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the next harness-owned turn of a goal that still executes after an explicit <c>turn.stop</c>. A stopped turn
    /// intentionally does not mutate the goal into paused or abandoned state; this owner command is the explicit recovery action.
    /// </summary>
    /// <remarks>
    /// With the owner's message <paramref name="say"/> (2026-12-11) the message is the chain's first turn, and the answer comes once that
    /// turn has started, with its id; otherwise at once, with none.
    /// </remarks>
    private async Task<TurnId?> ContinueAsync(ClientConnection from, SessionId session, string? say, CancellationToken cancellationToken)
    {
        SessionEntry entry = await sessions.ResumeAsync(session, cancellationToken).ConfigureAwait(false);
        entry.Presenter.Attach(from);
        if (sessions.Turns.IsRunning(session))
        {
            throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, say is null
                ? $"Goal of session {session} already has a running turn; wait for it to end before continuing it."
                : $"Goal of session {session} already has a running turn, so the message was not given this way. Give it to the turns that run: 'ag1s goal say {session} \"<text>\"'");
        }

        Kernel.Goals.OwnerMessage? said = say is { } text ? entry.Actor.Message(text) : null;
        await entry.Actor.EnsureGoalCanContinueAsync(cancellationToken).ConfigureAwait(false);
        Task<TurnResult> run = sessions.Turns.RunAsync(from, session, stop => entry.Actor.ContinueGoalAsync(said, stop), CancellationToken.None);
        ObserveContinuation(session, "continuing", run);
        return said is null ? null : await GivenAsync(said, run, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A resumed or continued goal belongs to its session, so the owner command answers before the long-running work ends.
    /// Do not swallow a fault in that detached task: without this observation the CLI can report a successful continuation
    /// although the actor rejected it before journaling a turn, leaving a supervisor with no durable explanation.
    /// </summary>
    private void ObserveContinuation(SessionId session, string action, Task<TurnResult> run)
    {
        _ = run.ContinueWith(
            ended => log.Error("goal", $"{action} goal of {session} ended unexpectedly before completion", ended.Exception?.GetBaseException()),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }

    /// <summary>A goal's limits from the wire (row D-P8-115): a member that is absent has no limit.</summary>
    internal static GoalBudgets LimitsOf(GoalBudgetBody limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return new GoalBudgets(limits.Tokens ?? GoalBudgets.NoLimit, limits.WallClockMs ?? GoalBudgets.NoLimit, limits.ToolCalls ?? GoalBudgets.NoLimitCount, limits.ModelRequests ?? GoalBudgets.NoLimitCount);
    }

    /// <summary>
    /// The owner's undo of one write or edit (plan revision 50, U7): the Host finds the operation's session, and the owner
    /// who sends the undo is asked about it, and about the restore's own write when the session's mode asks for one (U4).
    /// </summary>
    private async Task<OpUndoResultBody> UndoAsync(ClientConnection from, OperationId operation, CancellationToken cancellationToken)
    {
        SessionId session = (await reader.FindOperationAsync(operation, cancellationToken).ConfigureAwait(false))?.SessionId
            ?? throw new Ag1Exception(ErrorCodes.UndoNotPossible, $"No session has an operation {operation}.");
        SessionEntry entry = await sessions.LoadAsync(session, cancellationToken).ConfigureAwait(false);
        entry.Presenter.Attach(from);
        EventPayload outcome = await entry.Actor.UndoAsync(operation, Asker(from, session), cancellationToken).ConfigureAwait(false);
        return outcome is UndoNotApplied notApplied
            ? new OpUndoResultBody(operation, session, "not_applied", notApplied.Reason)
            : new OpUndoResultBody(operation, session, "completed");
    }

    /// <summary>Asks <paramref name="from"/> an owner question about <paramref name="session"/> as a host-control approval.</summary>
    private Func<OwnerQuestion, CancellationToken, Task<ControlConsumption>> Asker(ClientConnection from, SessionId session) =>
        (question, stop) => control.AskAsync(from, new ControlAction(question.Subject, StreamId.ForSession(session), question.ActionDigest, question.PolicyRevision, question.Fields), stop);

    /// <summary>A review's answer from its word on the wire; any other word is refused.</summary>
    private static bool DecisionOf(string decision) => decision switch
    {
        GoalReviewDecisions.Accept => true,
        GoalReviewDecisions.Return => false,
        _ => throw new MalformedValueException(ErrorCodes.TextMalformed, $"A review's answer is {GoalReviewDecisions.Accept} or {GoalReviewDecisions.Return}."),
    };
}
