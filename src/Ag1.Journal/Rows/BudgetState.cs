namespace Ag1.Journal.Rows;

/// <summary>Where a reservation of a goal's budget stands. Nothing is ever refunded on uncertainty (contract 11).</summary>
public enum BudgetState
{
    /// <summary>Never a state; the value of an unset field.</summary>
    None = 0,

    /// <summary>Reserved before dispatch and held, charged in full, until settled; stored as <c>Reserved</c>.</summary>
    Held,

    /// <summary>The provider reported the usage, which is charged.</summary>
    Settled,

    /// <summary>Dispatched but never reported; charged in full.</summary>
    Unresolved,

    /// <summary>Unresolved and reviewed by the user; still charged in full.</summary>
    Reviewed,
}
