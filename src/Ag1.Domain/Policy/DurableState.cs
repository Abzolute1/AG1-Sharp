namespace Ag1.Domain.Policy;

/// <summary>The widest scope of persistent state a tool can change (design spec §7.6).</summary>
public enum DurableState
{
    /// <summary>Nothing that outlives the call.</summary>
    None = 0,

    /// <summary>State of the session.</summary>
    Session,

    /// <summary>State kept for the workspace across sessions.</summary>
    Workspace,

    /// <summary>State kept for the user across workspaces.</summary>
    User,
}
