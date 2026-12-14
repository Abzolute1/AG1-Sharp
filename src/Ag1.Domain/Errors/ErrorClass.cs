namespace Ag1.Domain.Errors;

/// <summary>
/// How an error is handled: the recovery matrix of design spec §7.2. The zero value is <see cref="Bug"/> so
/// that an error raised without a deliberate classification is never retried or ignored.
/// </summary>
public enum ErrorClass
{
    /// <summary>An invariant the code should guarantee was violated.</summary>
    Bug = 0,

    /// <summary>External and likely to succeed later; retried with backoff.</summary>
    Transient,

    /// <summary>A bound was hit.</summary>
    Capacity,

    /// <summary>Input violates a contract.</summary>
    Validation,

    /// <summary>The action is not permitted.</summary>
    Policy,

    /// <summary>An optimistic check failed.</summary>
    Conflict,

    /// <summary>Authority is stale. Never retried; the process stops writing.</summary>
    Fenced,

    /// <summary>Stored data is wrong. Never retried; the journal becomes read-only.</summary>
    Integrity,

    /// <summary>The containment boundary could not be established or verified.</summary>
    Containment,

    /// <summary>A dependency failed non-transiently.</summary>
    External,

    /// <summary>A cooperative stop.</summary>
    Cancelled,
}
