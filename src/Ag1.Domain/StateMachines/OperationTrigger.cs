namespace Ag1.Domain.StateMachines;

/// <summary>The events that move an operation between states.</summary>
public enum OperationTrigger
{
    /// <summary><c>op.authorized</c>.</summary>
    Authorize = 0,

    /// <summary><c>op.approval_required</c>.</summary>
    RequireApproval,

    /// <summary><c>op.denied</c>.</summary>
    Deny,

    /// <summary><c>op.started</c>.</summary>
    Start,

    /// <summary><c>op.succeeded</c>.</summary>
    Succeed,

    /// <summary><c>op.failed</c>.</summary>
    Fail,

    /// <summary><c>op.cancelled</c>.</summary>
    Cancel,

    /// <summary><c>op.expired</c>.</summary>
    Expire,

    /// <summary><c>op.voided</c>.</summary>
    Void,

    /// <summary><c>op.interrupted</c>.</summary>
    Interrupt,
}
