namespace Ag1.Domain.Policy;

/// <summary>
/// How much a session may do without asking: the columns of the mode table (design spec §7.6), which the user knows as
/// the access level. The three levels offered are <see cref="Standard"/>, <see cref="FullAccess"/> and
/// <see cref="Interactive"/>, which is "Locked down" (the owner's decision of 2026-12-03); <see cref="Autonomous"/> and
/// <see cref="ReadOnly"/> stay for the policies and sessions that name them. <see cref="AccessLevels"/> is the table.
/// The numbers are stored: a new value is appended, never inserted.
/// </summary>
public enum SessionMode
{
    /// <summary>No mode was chosen; treated as the strictest.</summary>
    None = 0,

    /// <summary>Locked down: writing and executing in the write tier are asked; every command is contained.</summary>
    Interactive,

    /// <summary>Writing and executing are allowed; the fixed rules still ask.</summary>
    Autonomous,

    /// <summary>Nothing that changes the workspace is allowed.</summary>
    ReadOnly,

    /// <summary>
    /// Standard, the default: reading, editing and contained commands in the workspace run without asking; what leaves that box
    /// (the network, a command with the user's full rights, protected files, state kept beyond the workspace) is asked.
    /// </summary>
    Standard,

    /// <summary>
    /// Full access: nothing is asked but writing to a service as the user and what the owner marked to ask; a command the
    /// sandbox cannot run runs again with the user's own rights. Still journaled, shown and stoppable.
    /// </summary>
    FullAccess,
}
