namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>What a key does on the approval sheet (<see cref="SheetKeys"/>).</summary>
public enum SheetKey
{
    /// <summary>Nothing of the sheet's: the focused control has it.</summary>
    None = 0,

    /// <summary>Taken and dropped: nothing happens.</summary>
    Swallow,

    /// <summary>Denies the request.</summary>
    Deny,

    /// <summary>Approves the request, which may be approved.</summary>
    Approve,

    /// <summary>Opens the small card whole, or makes it small again.</summary>
    Open,
}
