namespace Ag1.Journal.Rows;

/// <summary>Whether a turn can still make model requests.</summary>
public enum TurnState
{
    /// <summary>The turn is in progress.</summary>
    Open = 0,

    /// <summary>The turn is over.</summary>
    Ended,
}
