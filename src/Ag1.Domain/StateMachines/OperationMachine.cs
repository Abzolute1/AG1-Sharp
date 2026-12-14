namespace Ag1.Domain.StateMachines;

/// <summary>The operation state machine as a pure function. Every pair not listed is illegal.</summary>
public static class OperationMachine
{
    /// <summary>Returns the state that follows <paramref name="state"/> under <paramref name="trigger"/>.</summary>
    public static Transition<OperationState> Next(OperationState state, OperationTrigger trigger) => (state, trigger) switch
    {
        (OperationState.Proposed, OperationTrigger.Authorize) => To(OperationState.Authorized),
        (OperationState.Proposed, OperationTrigger.RequireApproval) => To(OperationState.AwaitingApproval),
        (OperationState.Proposed, OperationTrigger.Deny) => To(OperationState.Denied),
        (OperationState.Proposed, OperationTrigger.Cancel) => To(OperationState.Cancelled),
        (OperationState.Proposed, OperationTrigger.Void) => To(OperationState.Voided),

        (OperationState.AwaitingApproval, OperationTrigger.Authorize) => To(OperationState.Authorized),
        (OperationState.AwaitingApproval, OperationTrigger.Deny) => To(OperationState.Denied),
        (OperationState.AwaitingApproval, OperationTrigger.Cancel) => To(OperationState.Cancelled),
        (OperationState.AwaitingApproval, OperationTrigger.Expire) => To(OperationState.Expired),
        (OperationState.AwaitingApproval, OperationTrigger.Void) => To(OperationState.Voided),

        (OperationState.Authorized, OperationTrigger.Start) => To(OperationState.Started),
        (OperationState.Authorized, OperationTrigger.Cancel) => To(OperationState.Cancelled),
        (OperationState.Authorized, OperationTrigger.Void) => To(OperationState.Voided),

        (OperationState.Started, OperationTrigger.Succeed) => To(OperationState.Succeeded),
        (OperationState.Started, OperationTrigger.Fail) => To(OperationState.Failed),
        (OperationState.Started, OperationTrigger.Cancel) => To(OperationState.Cancelled),
        (OperationState.Started, OperationTrigger.Interrupt) => To(OperationState.Interrupted),

        _ => Transition<OperationState>.Illegal(),
    };

    /// <summary>Whether no trigger can move an operation out of <paramref name="state"/>.</summary>
    public static bool IsTerminal(OperationState state) => state is
        OperationState.Denied or OperationState.Expired or OperationState.Voided or OperationState.Succeeded
        or OperationState.Failed or OperationState.Cancelled or OperationState.Interrupted;

    private static Transition<OperationState> To(OperationState state) => Transition<OperationState>.To(state);
}
