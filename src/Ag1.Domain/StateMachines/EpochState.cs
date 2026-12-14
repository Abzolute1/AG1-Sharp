namespace Ag1.Domain.StateMachines;

/// <summary>The life of a writer epoch (design spec §7.3.5).</summary>
public enum EpochState
{
    /// <summary>A writer holds this epoch.</summary>
    Open = 0,

    /// <summary>Terminal: the writer shut down cleanly.</summary>
    Closed,

    /// <summary>Terminal: a later opener found this epoch still open; its writer can never append again.</summary>
    Fenced,
}
