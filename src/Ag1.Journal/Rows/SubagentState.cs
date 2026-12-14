namespace Ag1.Journal.Rows;

/// <summary>Where a subagent stands (design spec §7.3.5 subagent; schema 6, D8).</summary>
public enum SubagentState
{
    /// <summary>Never a state; the value of an unset field.</summary>
    None = 0,

    /// <summary>Created by its parent's task operation; it has not run.</summary>
    Spawned,

    /// <summary>A run of it is under way.</summary>
    Running,

    /// <summary>It recorded a checkpoint and continues the same run.</summary>
    Checkpointed,

    /// <summary>It finished with a result.</summary>
    Completed,

    /// <summary>It ended without a result.</summary>
    Failed,

    /// <summary>It was stopped.</summary>
    Cancelled,

    /// <summary>Recovery found it running in an earlier epoch; it runs again only as a new run.</summary>
    Suspended,
}
