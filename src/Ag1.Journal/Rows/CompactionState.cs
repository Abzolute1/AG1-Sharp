namespace Ag1.Journal.Rows;

/// <summary>Where a summarising compaction stands (P4.4 contract 13; schema 6, D13).</summary>
public enum CompactionState
{
    /// <summary>Never a state; the value of an unset field.</summary>
    None = 0,

    /// <summary>Reserved: the session starts no turn until it is activated or abandoned. Stored as <c>Reserved</c>.</summary>
    Held,

    /// <summary>Its summary stands in place of the messages it covers.</summary>
    Activated,

    /// <summary>It was given up; nothing changed.</summary>
    Abandoned,
}
