namespace Ag1.Domain.StateMachines;

/// <summary>The events that end an epoch.</summary>
public enum EpochTrigger
{
    /// <summary>Clean shutdown: <c>journal.epoch_closed</c>.</summary>
    Close = 0,

    /// <summary>A later opener took over.</summary>
    Fence,
}
