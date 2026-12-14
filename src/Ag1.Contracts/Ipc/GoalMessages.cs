using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>goal.read</c> (plan revision 165, row D-P8-87): a session's latest goal as the desktop's tracker shows it, active or ended.
/// Read-only, and open to <c>automation</c>.
/// </summary>
/// <param name="SessionId">The session.</param>
public sealed record GoalReadBody(SessionId SessionId);

/// <summary>The response of <c>goal.read</c>.</summary>
/// <param name="Goal">The session's latest goal; absent when it never had one.</param>
public sealed record GoalStatusBody(GoalStateBody? Goal = null);

/// <summary>A goal, what it has spent and how its checks stand. Every text from the owner or the model is cut and never trusted.</summary>
/// <param name="Objective">What it is to achieve, whole as its start allowed it (at most 2,000 characters).</param>
/// <param name="Criteria">Its acceptance criteria as recorded, each cut at 1,024 characters.</param>
/// <param name="Mode"><c>direct</c> or <c>planFirst</c>.</param>
/// <param name="Phase">
/// Its phase in camel case: <c>planning</c>, <c>planSubmitted</c>, <c>executing</c>, <c>verifying</c>, <c>committing</c>,
/// <c>reviewRequired</c>, <c>stalled</c>, <c>completed</c> or <c>abandoned</c>.
/// </param>
/// <param name="Limits">Its budgets; a member that is absent has no limit (row D-P8-115).</param>
/// <param name="Spent">
/// What it has spent: the tokens charged (a settled request its reported tokens, any other its reservation), its tool calls, its model
/// requests, and the time its wall-clock budget has counted, up to now or up to its end.
/// </param>
/// <param name="ClockRunning">Whether its wall clock counts now: its session is at work and the goal has not ended.</param>
/// <param name="TurnOpen">Whether a turn of its session is open now, or the Host runs the turns that carry the goal on, between them as well.</param>
/// <param name="Verifiers">Each verifier pinned at its start, with its latest receipt of the goal.</param>
/// <param name="StartedUtc">When it started.</param>
/// <param name="StallReason">
/// Why it stalled, while it is stalled: <c>noProgress</c>, <c>repetition</c>, <c>budgetExhausted</c> (it is paused at a limit of its
/// budget, which the owner can raise or remove) or <c>usageUnresolved</c>; <c>paused</c> when the owner paused it (row D-P8-115).
/// </param>
/// <param name="EndedUtc">When it was completed or abandoned; absent while it lives.</param>
/// <param name="EndReason">Why it was abandoned, as the cancel gave it, cut at 1,024 characters; absent otherwise.</param>
/// <param name="Turns">
/// How many turns of its session ran while it was at work, the one that started it included (plan revision 171, row D-P8-93): the
/// harness starts the next by itself while the goal goes on.
/// </param>
/// <param name="LastTurn">
/// How the latest of those turns that ended ended, in camel case: <c>endTurn</c>, <c>maxTokens</c>, <c>refusal</c>, <c>cancelled</c>,
/// <c>requestLimit</c>, <c>failed</c> or <c>interrupted</c>; absent while none has.
/// </param>
public sealed record GoalStateBody(
    string Objective,
    IReadOnlyList<string> Criteria,
    string Mode,
    string Phase,
    GoalBudgetBody Limits,
    GoalBudgetBody Spent,
    bool ClockRunning,
    bool TurnOpen,
    IReadOnlyList<GoalVerifierBody> Verifiers,
    DateTimeOffset StartedUtc,
    string? StallReason = null,
    DateTimeOffset? EndedUtc = null,
    string? EndReason = null,
    int Turns = 0,
    string? LastTurn = null);

/// <summary>
/// A goal's four budgets, or what it spent of each; also the budgets <c>goal.start</c> and <c>goal.resume</c> may give. As limits, a member
/// that is absent has no limit (the owner, 2026-12-05, row D-P8-115); as what was spent, every member is there.
/// </summary>
/// <param name="Tokens">Tokens, input and output together.</param>
/// <param name="WallClockMs">Milliseconds of work: only while the Host runs and the session is at work.</param>
/// <param name="ToolCalls">Tool calls.</param>
/// <param name="ModelRequests">Model requests.</param>
public sealed record GoalBudgetBody(long? Tokens = null, long? WallClockMs = null, int? ToolCalls = null, int? ModelRequests = null);

/// <summary>
/// <c>goal.resume</c> (row D-P8-115): resumes the session's stalled or paused goal, and starts the turn that continues it.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="Limits">
/// The goal's new limits, its spend kept; a member that is absent has no limit, so that an empty object continues it without limit.
/// Absent to keep the limits as they are. Owner only, as the resume is.
/// </param>
/// <param name="Say">
/// The owner's message to the goal (2026-12-11): the first turn of the resumed chain, in the owner's words; the answer then comes once that
/// turn has started. Absent for the harness's continuation alone. Not taken by <c>goal.pause</c>.
/// </param>
public sealed record GoalResumeBody(SessionId SessionId, GoalBudgetBody? Limits = null, string? Say = null);

/// <summary><c>goal.continue</c>: carries on the session's goal that works; <paramref name="Say"/> as in <see cref="GoalResumeBody"/>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Say">The owner's message, the first turn of the chain; absent for the harness's continuation alone.</param>
public sealed record GoalContinueBody(SessionId SessionId, string? Say = null);

/// <summary><c>goal.say</c> (2026-12-11): the owner's message to the session's goal, the start of its next turn.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Text">The owner's words, 1 to 400,000 characters as a prompt.</param>
public sealed record GoalSayBody(SessionId SessionId, string Text);

/// <summary>The answer to <c>goal.say</c>, and to a resume or continue with a message: the turn that carries the message has started.</summary>
/// <param name="TurnId">That turn.</param>
public sealed record GoalSayResultBody(TurnId TurnId);

/// <summary>A verifier pinned at a goal's start, with its latest receipt of the goal.</summary>
/// <param name="Id">The verifier, for example <c>dotnet-test</c>.</param>
/// <param name="Kind"><c>build</c> or <c>test</c>.</param>
/// <param name="Status">
/// Its latest receipt's status in camel case: <c>passed</c>, <c>failed</c>, <c>noTests</c>, <c>timedOut</c> or
/// <c>inconclusive</c>; <c>notRun</c> when the goal has none.
/// </param>
/// <param name="AtUtc">When that receipt was recorded; absent when it never ran.</param>
/// <param name="Stale">
/// Whether a change of the workspace under the goal started after that check began, so that the receipt no longer stands for the
/// files as they are; a goal's <c>complete</c> asks for a current one.
/// </param>
public sealed record GoalVerifierBody(string Id, string Kind, string Status, DateTimeOffset? AtUtc = null, bool Stale = false);
