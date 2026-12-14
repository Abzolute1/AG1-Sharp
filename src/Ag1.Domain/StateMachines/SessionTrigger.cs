namespace Ag1.Domain.StateMachines;

/// <summary>The events that move a session between states.</summary>
public enum SessionTrigger
{
    /// <summary><c>session.suspended</c>.</summary>
    Suspend = 0,

    /// <summary><c>session.resumed</c>.</summary>
    Resume,

    /// <summary><c>session.closed</c>.</summary>
    Close,
}
