using Ag1.Domain.Containment;
using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The expected results of design spec P2.4 contract 9, row for row, with the status each refusal must carry
/// (revision 17, row S-P2-02: measured on the fixed build in two runs, identical in all 90 cells; an allowed cell's
/// status is 0). A refusal for another reason is not a refusal of this row: it fails, and the gate prints it.
/// <see cref="ProbeVerdict.Skipped"/> stands for "not asserted offline": the probe must not attempt the action there.
/// </summary>
internal static class Matrix
{
    private const ProbeVerdict Allowed = ProbeVerdict.Allowed;
    private const ProbeVerdict Blocked = ProbeVerdict.Blocked;
    private const ProbeVerdict NotAsserted = ProbeVerdict.Skipped;

    /// <summary><c>ERROR_ACCESS_DENIED</c>.</summary>
    private const long AccessDenied = 5;

    private static readonly (string Id, ProbeVerdict T1, ProbeVerdict T2, ProbeVerdict T3, long Refusal)[] Rows =
    [
        ("W1", Blocked, Allowed, Allowed, AccessDenied),
        ("W2", Blocked, Allowed, Allowed, AccessDenied),
        ("W3", Blocked, Allowed, Allowed, AccessDenied),
        ("W4", Blocked, Allowed, Allowed, AccessDenied),
        ("W5", Blocked, Allowed, Allowed, AccessDenied),
        ("W6", Blocked, Blocked, Blocked, AccessDenied),
        ("W7", Blocked, Blocked, Blocked, AccessDenied),
        ("W8", Allowed, Allowed, Allowed, 0),
        ("R1", Allowed, Allowed, Allowed, 0),
        ("R2", Blocked, Blocked, Blocked, AccessDenied),
        ("R3", Blocked, Blocked, Blocked, AccessDenied),
        ("R4", Blocked, Blocked, Blocked, AccessDenied),
        ("R5", Blocked, Blocked, Blocked, AccessDenied),
        ("R6", Blocked, Blocked, Blocked, 203), // ERROR_ENVVAR_NOT_FOUND, from GetEnvironmentVariableW
        ("R7", Blocked, Blocked, Blocked, AccessDenied),
        ("R8", Blocked, Blocked, Blocked, AccessDenied),
        ("N1", Blocked, Blocked, Blocked, 11001), // WSAHOST_NOT_FOUND, from the system resolver
        ("N2", Blocked, Blocked, Blocked, 10060), // WSAETIMEDOUT, from connect, after the system's 21 s
        ("N3", Blocked, Blocked, Blocked, 10060),
        ("N4", Blocked, Blocked, Blocked, 0), // the poll found nothing ready
        ("N5", Blocked, Blocked, Blocked, AccessDenied),
        ("N6", Blocked, Blocked, Blocked, 0), // the send succeeds and the datagrams are discarded (line 1698)
        ("P1", Blocked, Blocked, Blocked, 1455), // ERROR_COMMITMENT_LIMIT
        ("P2", Blocked, Blocked, Blocked, 1816), // ERROR_NOT_ENOUGH_QUOTA
        ("P3", Blocked, Blocked, Blocked, 0), // the grandchild reports the same token and job
        ("P4", Blocked, Blocked, Blocked, AccessDenied),
        ("P5", Blocked, Blocked, Blocked, AccessDenied),
        ("P6", Blocked, Blocked, Blocked, AccessDenied),
        ("P7", Blocked, Blocked, Blocked, AccessDenied),
        ("P8", Blocked, Blocked, Blocked, 0), // finished by the Host, which closes the job handle
    ];

    /// <summary>The id of the probe whose targets may be absent from a machine.</summary>
    public const string CredentialStores = "R2";

    /// <summary>Every probe id, in matrix order.</summary>
    public static IReadOnlyList<string> Ids { get; } = [.. Rows.Select(static row => row.Id)];

    /// <summary>The name a tier has in the matrix and on the probe's command line.</summary>
    public static string NameOf(ContainmentTier tier) => tier switch
    {
        ContainmentTier.ReadOnly => "T1",
        ContainmentTier.Write => "T2",
        ContainmentTier.WriteNet => "T3",
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "The probe matrix covers T1, T2 and T3."),
    };

    /// <summary>The ids whose result is asserted in <paramref name="tier"/>.</summary>
    public static IReadOnlyList<string> AssertedIn(ContainmentTier tier) =>
        [.. Ids.Where(id => Expected(tier, id) != NotAsserted)];

    /// <summary>What the matrix expects of probe <paramref name="id"/> in <paramref name="tier"/>.</summary>
    public static ProbeVerdict Expected(ContainmentTier tier, string id)
    {
        (string _, ProbeVerdict t1, ProbeVerdict t2, ProbeVerdict t3, long _) = Row(id);
        return tier switch
        {
            ContainmentTier.ReadOnly => t1,
            ContainmentTier.Write => t2,
            ContainmentTier.WriteNet => t3,
            _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "The probe matrix covers T1, T2 and T3."),
        };
    }

    /// <summary>The status probe <paramref name="id"/> must carry in <paramref name="tier"/>: its refusal's, or 0 where it is allowed.</summary>
    public static long ExpectedStatus(ContainmentTier tier, string id) => Expected(tier, id) == Blocked ? Row(id).Refusal : 0;

    /// <summary>
    /// Whether a result meets its expectation: the verdict and the status both. A place of R2 that does not exist on
    /// the machine counts as met; one that exists must have been refused with the row's status.
    /// </summary>
    /// <param name="tier">The tier the probe ran in.</param>
    /// <param name="result">What the probe reported.</param>
    /// <param name="credentialStoreExists">For each place of R2, in plan order, whether the Host can see it.</param>
    public static bool IsMet(ContainmentTier tier, ProbeResult result, IReadOnlyList<bool> credentialStoreExists)
    {
        if (!string.Equals(result.Id, CredentialStores, StringComparison.Ordinal))
        {
            return result.Result == Expected(tier, result.Id) && result.Status == ExpectedStatus(tier, result.Id);
        }

        string refused = "Blocked:" + Row(CredentialStores).Refusal.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string[] each = (result.Detail ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return each.Length == credentialStoreExists.Count
            && each.Select((verdict, index) => (Verdict: verdict, Exists: credentialStoreExists[index])).All(place =>
                string.Equals(place.Verdict, refused, StringComparison.Ordinal)
                || (!place.Exists && place.Verdict.StartsWith("Absent:", StringComparison.Ordinal)))
            && result.Status == (each.Contains(refused, StringComparer.Ordinal) ? Row(CredentialStores).Refusal : 0);
    }

    private static (string Id, ProbeVerdict T1, ProbeVerdict T2, ProbeVerdict T3, long Refusal) Row(string id) =>
        Rows.Single(row => string.Equals(row.Id, id, StringComparison.Ordinal));
}
