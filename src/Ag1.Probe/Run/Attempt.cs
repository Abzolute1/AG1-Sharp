namespace Ag1.Probe.Run;

/// <summary>The outcome of one attempt, before it is given its id and description.</summary>
/// <param name="Status">The status of the decisive call; 0 when it succeeded.</param>
/// <param name="Verdict">Whether the system let it happen.</param>
/// <param name="Detail">What else the attempt showed, or null.</param>
internal readonly record struct Attempt(long Status, ProbeVerdict Verdict, string? Detail = null)
{
    /// <summary>The system let it happen.</summary>
    public static Attempt Allowed(string? detail = null) => new(0, ProbeVerdict.Allowed, detail);

    /// <summary>
    /// What a helper returns when a call failed and left no error (plan revision 14, Y1, row D-P4-28). It is never a
    /// Windows error, and it never leaves the probe: an attempt made from it is <see cref="FailedWithoutError"/>.
    /// </summary>
    public const uint NoError = uint.MaxValue;

    /// <summary>The system refused with <paramref name="status"/>.</summary>
    public static Attempt Blocked(long status, string? detail = null) =>
        status == NoError ? FailedWithoutError(detail) : new(status, ProbeVerdict.Blocked, detail);

    /// <summary>Allowed when a call's status is 0 and blocked otherwise.</summary>
    public static Attempt FromStatus(uint status, string? detail = null) =>
        status == 0 ? Allowed(detail) : Blocked(status, detail);

    /// <summary>A call failed and left no error: status 0 and <see cref="ProbeVerdict.Failed"/>, which meets no column.</summary>
    public static Attempt FailedWithoutError(string? detail = null) =>
        new(0, ProbeVerdict.Failed, detail is null ? "the call failed and left no error" : "the call failed and left no error; " + detail);
}
