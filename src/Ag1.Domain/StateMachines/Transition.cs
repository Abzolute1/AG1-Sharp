using System.Runtime.InteropServices;

namespace Ag1.Domain.StateMachines;

/// <summary>
/// The outcome of asking a state machine for its next state: either the new state, or "illegal"
/// (design spec §7.3.5). Illegal is a value, not an exception, so callers decide how to report it.
/// </summary>
/// <typeparam name="TState">The machine's state enumeration.</typeparam>
[StructLayout(LayoutKind.Auto)]
public readonly record struct Transition<TState>
    where TState : struct, Enum
{
    private readonly TState _state;

    private Transition(TState state, bool isLegal)
    {
        _state = state;
        IsLegal = isLegal;
    }

    /// <summary>Whether the (state, trigger) pair is allowed.</summary>
    public bool IsLegal { get; }

    /// <summary>The state the machine moves to.</summary>
    /// <exception cref="InvalidOperationException">The transition is illegal.</exception>
    public TState State => IsLegal ? _state : throw new InvalidOperationException("An illegal transition has no target state.");

    /// <summary>Returns the target state when the transition is legal.</summary>
    public bool TryGetState(out TState state)
    {
        state = _state;
        return IsLegal;
    }

    internal static Transition<TState> To(TState state) => new(state, isLegal: true);

    internal static Transition<TState> Illegal() => default;
}
