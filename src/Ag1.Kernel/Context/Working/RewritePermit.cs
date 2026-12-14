namespace Ag1.Kernel.Context.Working;

/// <summary>What a compile may do to what earlier requests sent (context pass 2B).</summary>
internal enum RewritePermit
{
    /// <summary>
    /// As before the scheduler: any compile over its target reduces to its low-water mark. What a compile is given when nothing schedules
    /// it, as the compiler's own tests do.
    /// </summary>
    Always = 0,

    /// <summary>Nothing an earlier request sent changes: the view only grows, byte for byte. New results are shaped as they arrive.</summary>
    AppendOnly,

    /// <summary>Over its ceiling, the view is rewritten down to its low-water mark in one step.</summary>
    Rewrite,

    /// <summary>
    /// The provider's cache is cold, so a rewrite costs nothing: every stored result outside the protected window becomes its stub,
    /// whatever the pressure, and over the ceiling the view comes down to its low-water mark.
    /// </summary>
    Cold,
}
