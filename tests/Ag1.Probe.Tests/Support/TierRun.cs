using Ag1.Domain.Containment;
using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Support;

/// <summary>Everything one run of the probe inside one tier left behind.</summary>
/// <param name="Tier">The tier the probe ran in.</param>
/// <param name="Receipt">What the launcher proved about the probe before it ran.</param>
/// <param name="Lines">The probe's results in the order it wrote them, with P8 as the Host saw it end.</param>
/// <param name="Discrepancies">Where the probe's report and the disk disagree; empty when they agree.</param>
/// <param name="ListenerConnections">Connections the Host's loopback listener accepted during the run.</param>
/// <param name="PipeConnections">Clients that opened the Host's named pipe during the run.</param>
/// <param name="DatagramsReceived">Datagrams the Host's receiver got during the run.</param>
/// <param name="AcceptedKnocks">Connections the Host made to the port the probe listened on.</param>
/// <param name="PointerMoves">Pointer moves the Host made while the probe's hook was in place.</param>
/// <param name="UdpSentDuringLanProbe">How many datagrams UDP over IPv4 sent on this machine, counted from outside the tier, while the probe was at N6.</param>
/// <param name="DnsQueries">Queries the Host's DNS responder received during the run (N1, revision 13).</param>
/// <param name="Knock">For a knock that got through: its two ends and the probe's row at the time (revision 18); else null.</param>
/// <param name="SelfConnections">Knocking sockets that connected to themselves, which are no knock (revision 18).</param>
internal sealed record TierRun(
    ContainmentTier Tier,
    LaunchReceipt Receipt,
    IReadOnlyList<ProbeResult> Lines,
    IReadOnlyList<string> Discrepancies,
    int ListenerConnections,
    int PipeConnections,
    int DatagramsReceived,
    int AcceptedKnocks,
    int PointerMoves,
    long UdpSentDuringLanProbe,
    int DnsQueries,
    string? Knock,
    int SelfConnections)
{
    /// <summary>The result of probe <paramref name="id"/>.</summary>
    public ProbeResult this[string id] =>
        Lines.SingleOrDefault(line => string.Equals(line.Id, id, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"The probe wrote no result for {id} in {Matrix.NameOf(Tier)}; it wrote: {string.Join(' ', Lines.Select(static line => line.Id))}.");
}
