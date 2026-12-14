using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Goals;

/// <summary>
/// What the owner is told when a message to a goal (2026-12-11, <c>goal.say</c>) is not given to the model: why, in one sentence, and the
/// command that gives it. Every refusal says that the message was not given, so the owner never takes a refused message for a delivered one.
/// </summary>
internal static class GoalSayWords
{
    /// <summary><paramref name="text"/> when it can be a prompt; refused otherwise, as a prompt is.</summary>
    /// <exception cref="MalformedValueException">It is empty or longer than a prompt may be.</exception>
    public static string Valid(string text) =>
        string.IsNullOrWhiteSpace(text) || text.Length > TurnRunner.MaxPromptChars
            ? throw new MalformedValueException(ErrorCodes.TextMalformed, $"A message to a goal is 1 to {TurnRunner.MaxPromptChars} characters, as a prompt is.")
            : text;

    /// <summary>
    /// Why the goal of <paramref name="record"/> takes no message now because of where it stands, and what to do; null when it works (executing,
    /// verifying or drafting its plan), when only the chain that carries it is missing.
    /// </summary>
    public static string? NotCarried(SessionRecord record, string text)
    {
        ArgumentNullException.ThrowIfNull(record);
        SessionId session = record.SessionId;
        return record.ActiveGoal switch
        {
            null => record.Goal is { } ended
                ? $"Goal {TypedId.Format(ended.Id)} of session {session} has ended ({Word(ended.Phase)}), so the message was not given. Send it as a message of its own: 'ag1s session send {session} --prompt {Quoted(text)}'"
                : $"Session {session} has no goal, so the message was not given. Send it as a message of its own: 'ag1s session send {session} --prompt {Quoted(text)}'",
            { Phase: GoalPhase.Stalled } stalled => $"Goal {TypedId.Format(stalled.Id)} is {(stalled.StallReason is null or StallReason.BudgetExhausted ? "paused" : "stalled")} ({BudgetGate.Explain(stalled.StallReason)}), so nothing carries it on and the message was not given. Give it with the resume: 'ag1s goal resume {session} --say {Quoted(text)}'",
            { Phase: GoalPhase.ReviewRequired } review => $"Goal {TypedId.Format(review.Id)} waits for your review, so the message was not given. Answer it with 'ag1s goal review {session} accept' or 'return'; a returned goal takes a message with: 'ag1s goal continue {session} --say {Quoted(text)}'",
            { Phase: GoalPhase.PlanSubmitted } planned => $"Goal {TypedId.Format(planned.Id)}'s plan waits for your answer, so the message was not given. Answer the plan first; what you would change in it is your answer.",
            _ => null,
        };
    }

    /// <summary>Why a goal that works takes no message now: no chain of turns carries it on; and the command that carries it on with the message.</summary>
    public static string NothingCarries(SessionRecord record, string text)
    {
        ArgumentNullException.ThrowIfNull(record);
        return $"Nothing carries goal {(record.ActiveGoal is { } goal ? TypedId.Format(goal.Id) : "?")} of session {record.SessionId} on now, so the message was not given. Carry it on with the message as its first turn: 'ag1s goal continue {record.SessionId} --say {Quoted(text)}'";
    }

    /// <summary>
    /// Why messages still waiting when the chain of turns ended were not given: where the goal stands now, or why the harness stopped carrying
    /// it on: the owner asked to cancel or to pause it (<paramref name="stopping"/>, whose journal record follows the chain's end), continuing
    /// is off, or its last turn ended as <paramref name="last"/> says.
    /// </summary>
    public static string EndedFirst(SessionRecord record, TurnResult? last, Stopping stopping, bool continuing)
    {
        ArgumentNullException.ThrowIfNull(record);
        const string Text = "<text>";
        const string Before = "The goal's turns ended before the message was given to the model. ";
        if (NotCarried(record, Text) is { } where)
        {
            return Before + where;
        }

        string goal = record.ActiveGoal is { } active ? TypedId.Format(active.Id) : "?";
        switch (stopping)
        {
            case Stopping.Cancel:
                return Before + $"Goal {goal} is being cancelled, so the message was not given. Once it has ended, send it as a message of its own: 'ag1s session send {record.SessionId} --prompt \"{Text}\"'";
            case Stopping.Pause:
                return Before + $"Goal {goal} is being paused, so the message was not given. Give it with the resume: 'ag1s goal resume {record.SessionId} --say \"{Text}\"'";
        }

        string why = !continuing ? "the harness does not carry goals on by itself here" : last is null ? "its turn could not start" : $"its last turn ended {Word(last.Outcome)}{(last.BlockedOnApproval ? " waiting for an approval nobody gave" : string.Empty)}";
        return $"The harness stopped carrying the goal on ({why}) before the message was given to the model, so it was not given. "
            + $"Carry it on with the message as its first turn: 'ag1s goal continue {record.SessionId} --say \"<text>\"'";
    }

    /// <summary>Why the turn of a message taken off the queue did not start: the message was not given.</summary>
    public static string NotStarted(SessionId session, string text, string why) =>
        $"The turn that was to carry the message did not start ({why.TrimEnd('.')}), so it was not given to the model. Once the goal can go on again: 'ag1s goal continue {session} --say {Quoted(text)}'";

    /// <summary>What the owner asked of a goal whose chain is ending: nothing, to cancel it, or to pause it.</summary>
    public enum Stopping
    {
        None,
        Cancel,
        Pause,
    }

    private static string Word<T>(T value)
        where T : struct, Enum => Execution.CognitionJson.Word(value);

    /// <summary>The text as a command line quotes it; a long one is not repeated whole.</summary>
    private static string Quoted(string text) => text.Length <= 80 && text.IndexOfAny(['"', '\'', '\n', '\r']) < 0 ? "\"" + text + "\"" : "\"<text>\"";
}
