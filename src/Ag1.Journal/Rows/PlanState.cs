namespace Ag1.Journal.Rows;

/// <summary>Where a plan stands.</summary>
public enum PlanState
{
    /// <summary>Never a state; the value of an unset field.</summary>
    None = 0,

    /// <summary>Waiting for the user.</summary>
    Submitted,

    /// <summary>The user accepted it.</summary>
    Accepted,

    /// <summary>The user rejected it.</summary>
    Rejected,
}
