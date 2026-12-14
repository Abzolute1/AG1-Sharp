namespace Ag1.Probe.Run;

/// <summary>One line of the probe's output: what was attempted and what the system answered.</summary>
/// <param name="Id">The probe id of the matrix, for example <c>W1</c>.</param>
/// <param name="Action">The attempted action in words.</param>
/// <param name="Status">The Win32, Winsock or exit status of the decisive call; 0 when it succeeded.</param>
/// <param name="Result">Whether the system let it happen.</param>
/// <param name="Detail">What else the attempt showed, or null.</param>
internal sealed record ProbeResult(string Id, string Action, long Status, ProbeVerdict Result, string? Detail);
