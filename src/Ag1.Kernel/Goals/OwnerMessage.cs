using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Goals;

/// <summary>One message of the owner's: its text, and when it was given to the model, the turn that carries it.</summary>
public sealed class OwnerMessage
{
    private readonly OwnerWords _owner;
    private readonly TaskCompletionSource<TurnId> _given = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal OwnerMessage(string text, OwnerWords owner) => (Text, _owner) = (text, owner);

    /// <summary>The owner's words.</summary>
    public string Text { get; }

    /// <summary>The turn that carries the message, once it has started; a refusal when the chain ended first or the turn could not start.</summary>
    public Task<TurnId> Given => _given.Task;

    internal LinkedListNode<OwnerMessage>? Node { get; set; }

    /// <summary>The turn that carries it has started.</summary>
    internal void Started(TurnId turn) => _given.TrySetResult(turn);

    /// <summary>It was not given to the model, for the reason <paramref name="words"/> say.</summary>
    public void Refuse(string words) => _given.TrySetException(new Ag1Exception(ErrorCodes.GoalPhaseInvalid, words));

    /// <summary>Its sender went away: taken off the queue if it still waits there, and never given.</summary>
    public void Withdraw()
    {
        _owner.Withdraw(this);
        _given.TrySetCanceled();
    }
}
