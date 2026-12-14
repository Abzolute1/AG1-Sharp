namespace Ag1.Journal.Rows;

/// <summary>Where a task-state entry stands. Only an active entry can change.</summary>
public enum TaskEntryStatus
{
    /// <summary>Never a status; the value of an unset field.</summary>
    None = 0,

    /// <summary>Part of the task state.</summary>
    Active,

    /// <summary>Settled.</summary>
    Resolved,

    /// <summary>Replaced by another entry.</summary>
    Superseded,
}
