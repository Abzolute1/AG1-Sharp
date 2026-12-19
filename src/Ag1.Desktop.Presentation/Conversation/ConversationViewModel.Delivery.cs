using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

public sealed partial class ConversationViewModel
{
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
            ConversationBody history = await ReadAsync(beforeSeq: null, turns: 2, limit.Token).ConfigureAwait(false);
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

    private void BeginSend(string text, bool pends)
    {
        Transcript.Pending.Leaves();
        _batch.Then(() =>
        {
            IsSending = true;
            IsRunning = true;
            Notice = null;
            Offers.Close();
            _ = !pends || Transcript.Pending.Show(text);
        });
    }

    private void Enqueue(QueuedPrompt? queued, string text, bool planFirst, IReadOnlyList<string>? attachments, Goals.GoalRequest? goal)
    {
        _batch.Then(() =>
        {
            Transcript.Pending.Withdraw(text);
            if (queued is null)
            {
                Queue.Add(text, planFirst, attachments, goal);
            }
            else
            {
                Queue.Items.Insert(0, queued);
            }

            SendNext();
        });
    }

    /// <summary>Resume a refused follow-up only at the owner's request, with its files and goal settings intact.</summary>
    public void RetryQueued(QueuedPrompt item)
    {
        if (Queue.Items.Count > 0 && ReferenceEquals(Queue.Items[0], item) && item.Held)
        {
            Queue.Items[0] = item with { Held = false };
            SendNext();
        }
    }

    /// <summary>Discard a waiting or refused message, then let the next one proceed in order.</summary>
    public void RemoveQueued(QueuedPrompt item)
    {
        Queue.Remove(item);
        SendNext();
    }
}
