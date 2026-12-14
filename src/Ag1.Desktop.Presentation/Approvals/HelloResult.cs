namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>What Windows Hello answered (C36).</summary>
public enum HelloResult
{
    /// <summary>Never an answer.</summary>
    None = 0,

    /// <summary>The person confirmed.</summary>
    Verified,

    /// <summary>The person cancelled, or Windows Hello did not recognise them.</summary>
    NotVerified,

    /// <summary>Windows Hello is not set up on this PC, or cannot be asked now.</summary>
    Unavailable,
}
