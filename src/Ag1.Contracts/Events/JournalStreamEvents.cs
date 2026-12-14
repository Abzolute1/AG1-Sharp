using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Events;

/// <summary><c>journal.epoch_opened</c>: a writer took the journal. Appended by recovery, never by callers.</summary>
/// <param name="Epoch">The epoch that is now open.</param>
/// <param name="PreviousEpoch">The epoch before it; 0 when this is the first.</param>
/// <param name="PreviousEpochState">How the previous epoch ended: <c>Fenced</c> if it was found open, else <c>Closed</c>. Absent for the first epoch.</param>
/// <param name="HostPid">The process id of the writer.</param>
/// <param name="HostVersion">The version of the writer.</param>
public sealed record EpochOpened(
    int Epoch,
    int PreviousEpoch,
    int HostPid,
    string HostVersion,
    EpochState? PreviousEpochState = null) : EventPayload;

/// <summary><c>journal.epoch_closed</c>: the writer shut down cleanly.</summary>
/// <param name="Epoch">The epoch that closed.</param>
public sealed record EpochClosed(int Epoch) : EventPayload;

/// <summary><c>journal.recovery_completed</c>: what recovery made terminal when the epoch opened.</summary>
public sealed record RecoveryCompleted(
    int Epoch,
    int OperationsVoided,
    int OperationsInterrupted,
    int ApprovalsVoided,
    int TicketsVoided,
    int SessionsSuspended) : EventPayload;
