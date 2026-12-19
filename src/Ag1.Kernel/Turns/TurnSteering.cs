using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// One owner update can wait outside the actor's mailbox. Only the turn itself can take it,
/// after the response and its calls. A late sender cannot reach the session's next turn.
/// </summary>
internal sealed class TurnSteering
{
    private readonly Lock _gate = new();
    private TurnId? _current;
    private Update? _waiting;

    public void Open(TurnId turn)
    {
        lock (_gate)
        {
            _current = turn;
        }
    }

    public async Task<bool> SendAsync(TurnId turn, string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text) || text.Length > ContextRecorded.MaxSteeringChars || text.Contains('\0', StringComparison.Ordinal))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"Send 1 to {ContextRecorded.MaxSteeringChars} characters of plain text to the running turn.");
        }

        var update = new Update(text, cancellationToken);
        lock (_gate)
        {
            if (_current != turn || _waiting is not null)
            {
                return false;
            }

            _waiting = update;
        }

        // Once claimed the journal decides the outcome, even if the sender disconnects.
        await using CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            lock (_gate)
            {
                if (ReferenceEquals(_waiting, update))
                {
                    _waiting = null;
                    update.Done.TrySetCanceled(cancellationToken);
                }
            }
        });
        return await update.Done.Task.ConfigureAwait(false);
    }

    public async Task<bool> RecordAsync(TurnHistory history, TurnId turn, int after, GoalRecord? goal, TimeProvider time, CancellationToken cancellationToken)
    {
        Update update;
        lock (_gate)
        {
            if (_current != turn || _waiting is null || _waiting.Withdraw.IsCancellationRequested || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            if (goal is not null && (goal.Phase is not (GoalPhase.Executing or GoalPhase.Planning or GoalPhase.Verifying)
                || goal.Ledger.Exhausted || goal.Ledger.OutOfTime(BudgetGate.Elapsed(goal, time))))
            {
                return false;
            }

            update = _waiting;
            _waiting = null;
        }

        bool recorded = false;
        try
        {
            await history.SteerAsync(turn, after, update.Text).ConfigureAwait(false);
            recorded = true;
            return true;
        }
        finally
        {
            update.Done.TrySetResult(recorded);
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            _current = null;
            _waiting?.Done.TrySetResult(false);
            _waiting = null;
        }
    }

    private sealed class Update(string text, CancellationToken withdraw)
    {
        public string Text { get; } = text;

        public CancellationToken Withdraw { get; } = withdraw;

        public TaskCompletionSource<bool> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
