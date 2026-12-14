namespace Ag1.Domain.StateMachines;

/// <summary>The epoch state machine as a pure function.</summary>
public static class EpochMachine
{
    /// <summary>Returns the state that follows <paramref name="state"/> under <paramref name="trigger"/>.</summary>
    public static Transition<EpochState> Next(EpochState state, EpochTrigger trigger) => (state, trigger) switch
    {
        (EpochState.Open, EpochTrigger.Close) => Transition<EpochState>.To(EpochState.Closed),
        (EpochState.Open, EpochTrigger.Fence) => Transition<EpochState>.To(EpochState.Fenced),
        _ => Transition<EpochState>.Illegal(),
    };
}
