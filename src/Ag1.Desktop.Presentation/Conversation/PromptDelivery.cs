using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>Distinguishes an accepted turn from an unsent draft, including verifier failures before a goal opens.</summary>
internal sealed class PromptDelivery(HostConnection connection, SessionId sessionId, PendingPrompt pending, CancellationToken lifetime)
{
    public async Task<(bool Taken, string? Notice)> SubmitAsync(QueuedPrompt prompt, PromptOfferBody? offer, Contracts.Model.ImageTool? images, CancellationToken stop)
    {
        (string text, bool planFirst, IReadOnlyList<string>? attachments, Goals.GoalRequest? goal) = prompt;
        bool pends = !planFirst && goal is null;
        string? notice;
        bool taken;
        try
        {
            // With Plan chosen under the input (C33), the message starts a goal in plan-first mode: the model investigates,
            // and its plan waits for the owner's approval.
            TurnResultBody result = planFirst || goal is not null
                ? await connection.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, goal?.Body(sessionId, text) ?? new GoalStartBody(sessionId, text, Mode: GoalModes.PlanFirst), stop).ConfigureAwait(false)
                : await connection.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(sessionId, text, attachments, offer)
                {
                    Images = offer is null ? ChatImageSource.ForMessage(images, text, attachments?.Count ?? 0) : null,
                }, stop).ConfigureAwait(false);
            taken = pends || !await FailedBeforeGoalAsync(result).ConfigureAwait(false);
            notice = taken ? TurnNotices.Of(result) : TurnNotices.NotStarted(result, planFirst);
        }
        catch (HostCallException refused) when (stop.IsCancellationRequested && string.Equals(refused.Code, Ag1.Domain.Errors.ErrorCodes.ToolCancelled.Value, StringComparison.Ordinal))
        {
            // Cancellation reached the Host before the actor journaled a turn.
            // Give an unaccepted draft back and avoid a misleading service error.
            taken = pends && pending.Taken;
            notice = "Stopped.";
        }
        catch (HostCallException refused)
        {
            taken = pends && pending.Taken;
            // In plain words with what to do, never the service's ids, codes or state names (2026-12-03).
            notice = HostRefusals.Words(refused, planFirst ? "The plan was not started." : goal is not null ? "The goal was not started." : "Your message was not sent.");
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            taken = pends && pending.Taken;
            notice = lifetime.IsCancellationRequested ? null : "The connection to the background service ended before the turn did.";
        }

        return (taken, notice);
    }

    // A turn can be journaled before verifier discovery records a goal. Only restore a failed
    // opening, never the prompt of a later turn that failed while carrying an accepted goal.
    private async Task<bool> FailedBeforeGoalAsync(TurnResultBody result)
    {
        if (result is not { Outcome: TurnOutcome.Failed, Requests: 0 })
        {
            return false;
        }

        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3), TimeProvider.System);
            ConversationBody history = await connection.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(sessionId, 2, null), limit.Token).ConfigureAwait(false);
            if (history.Turns.FirstOrDefault(turn => turn.TurnId == result.TurnId) is { Outcome: TurnOutcome.Failed } recorded)
            {
                return recorded.UnderGoal != true && recorded.GoalTurn is null && recorded.Offer is null;
            }
        }
        catch (Exception error) when (error is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Keep the original failure. A failed read does not make a recorded goal safe to submit twice.
        }

        // These failures occur during verifier discovery before the first model request.
        return result.ErrorCode is "AG1-TOL-019" or "AG1-TOL-020";
    }
}
