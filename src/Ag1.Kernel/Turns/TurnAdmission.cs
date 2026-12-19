using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>Rejects a prompt before starting a tool host, storing the prompt or opening a turn.</summary>
internal static class TurnAdmission
{
    public static void Validate(SessionRecord record, string prompt)
    {
        if (record.State != SessionState.Active)
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, $"Session {record.SessionId} is {record.State}; it takes no prompt until it is resumed.");
        }

        if (record.ActiveGoal is { Phase: GoalPhase.Stalled } stalled)
        {
            // A turn of a stalled goal would spend outside any reservation and act under it (plan revision 47, R2).
            // A goal the owner paused, or one paused at a limit, is called paused (row D-P8-115).
            string state = stalled.StallReason is null or StallReason.BudgetExhausted ? "paused" : "stalled";
            throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Goal {TypedId.Format(stalled.Id)} is {state} ({BudgetGate.Why(stalled)}); the session takes no prompt until the user resumes the goal or cancels it.");
        }

        if (record.OpenTurn is not null)
        {
            throw new Ag1Exception(ErrorCodes.TurnInProgress, $"Session {record.SessionId} already has a turn in progress.");
        }

        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > TurnRunner.MaxPromptChars)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"A prompt is 1 to {TurnRunner.MaxPromptChars} characters.");
        }
    }
}
