namespace Ag1.Domain.StateMachines;

/// <summary>The events that move an approval between states.</summary>
public enum ApprovalTrigger
{
    /// <summary><c>approval.granted</c>.</summary>
    Grant = 0,

    /// <summary><c>approval.denied</c>.</summary>
    Deny,

    /// <summary><c>approval.expired</c>.</summary>
    Expire,

    /// <summary><c>approval.voided</c>.</summary>
    Void,

    /// <summary><c>approval.consumed</c>.</summary>
    Consume,
}
