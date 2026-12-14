namespace Ag1.Domain.StateMachines;

/// <summary>The session state machine as a pure function.</summary>
public static class SessionMachine
{
    /// <summary>Returns the state that follows <paramref name="state"/> under <paramref name="trigger"/>.</summary>
    public static Transition<SessionState> Next(SessionState state, SessionTrigger trigger) => (state, trigger) switch
    {
        (SessionState.Active, SessionTrigger.Suspend) => To(SessionState.Suspended),
        (SessionState.Active, SessionTrigger.Close) => To(SessionState.Closed),
        (SessionState.Suspended, SessionTrigger.Resume) => To(SessionState.Active),
        (SessionState.Suspended, SessionTrigger.Close) => To(SessionState.Closed),
        _ => Transition<SessionState>.Illegal(),
    };

    private static Transition<SessionState> To(SessionState state) => Transition<SessionState>.To(state);
}
