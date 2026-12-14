namespace Ag1.Journal.Rows;

/// <summary>Where a background job stands (P4.4 contract 15). <c>Exited</c> and <c>Unknown</c> are final.</summary>
public enum JobState
{
    /// <summary>Never a state; the value of an unset field.</summary>
    None = 0,

    /// <summary>Committed before the launch; no process yet.</summary>
    Intent,

    /// <summary>Its process exists.</summary>
    Running,

    /// <summary>It ended, and its exit is recorded.</summary>
    Exited,

    /// <summary>Recovery found it from an earlier epoch; nothing is known of its process, which is never adopted.</summary>
    Unknown,
}
