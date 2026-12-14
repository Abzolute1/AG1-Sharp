namespace Ag1.Domain.Containment;

/// <summary>
/// The containment tier an action runs in (design spec §6.3). The tier is part of the action digest, so an
/// approval for one tier can never authorise the same call in another.
/// </summary>
public enum ContainmentTier
{
    /// <summary>No tier has been assigned; never valid for an action.</summary>
    None = 0,

    /// <summary>T1: read the workspace, no network.</summary>
    ReadOnly = 1,

    /// <summary>T2: read and write the workspace, no network.</summary>
    Write = 2,

    /// <summary>T3: read and write the workspace, outbound internet.</summary>
    WriteNet = 3,

    /// <summary>T4: the user's own token; always asks.</summary>
    HostControl = 4,
}
