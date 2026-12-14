namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// What a key does while the approval sheet is open (design spec §7.10 rule 4; v11, stage D), wherever the focus is in it:
/// Enter never approves, and does nothing at all, so that a held or a stray Enter cannot answer; Escape denies; Alt+A approves, and
/// only once the request may be approved (every field read whole, not expired, not answered), so that it cannot be hit by
/// accident before the content was shown; Alt+D opens or closes the card (the owner's small card of 2026-12-13). Every other key is the
/// focused control's.
/// </summary>
public static class SheetKeys
{
    /// <summary>What <paramref name="key"/> does, the platform's name of it, with Alt or Control held as said.</summary>
    public static SheetKey Decide(string key, bool alt, bool control, bool canApprove)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key switch
        {
            "Enter" => SheetKey.Swallow,
            "Escape" => SheetKey.Deny,
            "A" when alt && !control => canApprove ? SheetKey.Approve : SheetKey.Swallow,
            "D" when alt && !control => SheetKey.Open,
            _ => SheetKey.None,
        };
    }
}
