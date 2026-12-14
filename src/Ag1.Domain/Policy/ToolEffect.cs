namespace Ag1.Domain.Policy;

/// <summary>What a tool can do to the world; it drives the policy decision and the tier (design spec §7.6).</summary>
public enum ToolEffect
{
    /// <summary>Never a declared effect; a tool without an effect cannot be registered.</summary>
    None = 0,

    /// <summary>Reads the workspace and changes nothing.</summary>
    Read,

    /// <summary>Changes only the session's own state.</summary>
    StateOnly,

    /// <summary>Changes files of the workspace.</summary>
    WriteWorkspace,

    /// <summary>Runs a program inside a containment tier.</summary>
    Execute,

    /// <summary>Reaches the network through the Host.</summary>
    Network,

    /// <summary>Acts with the user's own authority; always asked, never ambient (SI-11).</summary>
    HostControl,
}
