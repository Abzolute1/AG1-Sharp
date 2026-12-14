namespace Ag1.Domain.StateMachines;

/// <summary>The life of one approval request (design spec §7.3.5).</summary>
public enum ApprovalState
{
    /// <summary>Shown to the user; no answer yet.</summary>
    Requested = 0,

    /// <summary>The user said yes; usable once, briefly.</summary>
    Granted,

    /// <summary>Terminal: the user said no.</summary>
    Denied,

    /// <summary>Terminal: the request or the grant timed out.</summary>
    Expired,

    /// <summary>Terminal: withdrawn because what it bound to has changed.</summary>
    Voided,

    /// <summary>Terminal: used to authorise its operation.</summary>
    Consumed,
}
