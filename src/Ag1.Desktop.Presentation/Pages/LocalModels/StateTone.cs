namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// How a row's state line reads (no colour anywhere: the owner's "no green dots" of 2026-11-24): a fine state in the row line's quiet colour
/// ("Connected", "Fits on the graphics card"), a problem in the primary text colour with a small outline icon ("Too large for the
/// graphics card", "Key not accepted", a failed test), or nothing to say.
/// </summary>
public enum StateTone
{
    /// <summary>Nothing to say; no mark.</summary>
    None,

    /// <summary>All is well: said quietly.</summary>
    Fine,

    /// <summary>Something needs the person's eye: said plainly, with the outline mark.</summary>
    Problem,
}
