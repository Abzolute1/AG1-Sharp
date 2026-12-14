namespace Ag1.Domain.StateMachines;

/// <summary>The life of one side-effecting operation (design spec §7.3.5).</summary>
public enum OperationState
{
    /// <summary>Recorded; policy has not decided yet.</summary>
    Proposed = 0,

    /// <summary>Policy asked the user.</summary>
    AwaitingApproval,

    /// <summary>Permitted; a ticket may be issued.</summary>
    Authorized,

    /// <summary>The request may have left the host; the effect is unknown until a receipt arrives.</summary>
    Started,

    /// <summary>Terminal: refused by policy or by the user.</summary>
    Denied,

    /// <summary>Terminal: its approval timed out.</summary>
    Expired,

    /// <summary>Terminal: its authority was withdrawn before it started.</summary>
    Voided,

    /// <summary>Terminal: completed with a receipt.</summary>
    Succeeded,

    /// <summary>Terminal: completed with an error.</summary>
    Failed,

    /// <summary>Terminal: stopped cooperatively.</summary>
    Cancelled,

    /// <summary>Terminal: the host died while it was started; it is never re-executed.</summary>
    Interrupted,
}
