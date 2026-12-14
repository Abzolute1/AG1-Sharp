namespace Ag1.Domain.StateMachines;

/// <summary>Why an operation, approval or ticket was withdrawn (design spec §7.3.5).</summary>
public enum VoidReason
{
    /// <summary>It belonged to an earlier writer epoch.</summary>
    EpochFenced = 0,

    /// <summary>The workspace changed after it was requested.</summary>
    WorkspaceMutated,

    /// <summary>The policy changed after it was requested.</summary>
    PolicyChanged,

    /// <summary>Its operation was cancelled.</summary>
    OperationCancelled,

    /// <summary>Its session was closed.</summary>
    SessionClosed,
}
