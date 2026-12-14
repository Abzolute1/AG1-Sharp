namespace Ag1.Domain.StateMachines;

/// <summary>The life of a session (design spec §7.3.5).</summary>
public enum SessionState
{
    /// <summary>Accepting work.</summary>
    Active = 0,

    /// <summary>Stopped by recovery, a bug or an integrity failure; resumes only by an explicit user command.</summary>
    Suspended,

    /// <summary>Terminal.</summary>
    Closed,
}
