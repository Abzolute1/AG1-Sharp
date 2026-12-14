namespace Ag1.Kernel.Sessions;

/// <summary>Where a task-state entry stands, as the Kernel knows it.</summary>
internal enum TaskEntryStatus
{
    /// <summary>Never a status; the value of an unset field.</summary>
    None = 0,

    /// <summary>It counts.</summary>
    Active,

    /// <summary>It was settled.</summary>
    Resolved,

    /// <summary>Another entry replaced it.</summary>
    Superseded,
}
