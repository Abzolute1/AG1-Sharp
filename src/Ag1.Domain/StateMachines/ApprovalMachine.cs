namespace Ag1.Domain.StateMachines;

/// <summary>The approval state machine as a pure function, with its two timers.</summary>
public static class ApprovalMachine
{
    /// <summary>How long a request waits for an answer.</summary>
    public static readonly TimeSpan RequestTimeToLive = TimeSpan.FromSeconds(600);

    /// <summary>How long a granted approval may be used.</summary>
    public static readonly TimeSpan GrantTimeToLive = TimeSpan.FromSeconds(30);

    /// <summary>Returns the state that follows <paramref name="state"/> under <paramref name="trigger"/>.</summary>
    public static Transition<ApprovalState> Next(ApprovalState state, ApprovalTrigger trigger) => (state, trigger) switch
    {
        (ApprovalState.Requested, ApprovalTrigger.Grant) => To(ApprovalState.Granted),
        (ApprovalState.Requested, ApprovalTrigger.Deny) => To(ApprovalState.Denied),
        (ApprovalState.Requested, ApprovalTrigger.Expire) => To(ApprovalState.Expired),
        (ApprovalState.Requested, ApprovalTrigger.Void) => To(ApprovalState.Voided),

        (ApprovalState.Granted, ApprovalTrigger.Consume) => To(ApprovalState.Consumed),
        (ApprovalState.Granted, ApprovalTrigger.Expire) => To(ApprovalState.Expired),
        (ApprovalState.Granted, ApprovalTrigger.Void) => To(ApprovalState.Voided),

        _ => Transition<ApprovalState>.Illegal(),
    };

    /// <summary>Whether no trigger can move an approval out of <paramref name="state"/>.</summary>
    public static bool IsTerminal(ApprovalState state) => state is
        ApprovalState.Denied or ApprovalState.Expired or ApprovalState.Voided or ApprovalState.Consumed;

    private static Transition<ApprovalState> To(ApprovalState state) => Transition<ApprovalState>.To(state);
}
