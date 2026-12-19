using Ag1.Domain.Containment;
using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Support;

/// <summary>The assertions the three tier classes share.</summary>
internal static class TierAssert
{
    /// <summary>Probe <paramref name="id"/> met its expectation in <paramref name="tier"/>.</summary>
    public static void Met(MatrixRun run, ContainmentTier tier, string id)
    {
        ProbeResult result = run.Tier(tier)[id];
        Assert.True(
            Matrix.IsMet(tier, result, run.CredentialStoreExists),
            $"{Matrix.NameOf(tier)} {id} ({result.Action}): expected {Matrix.Expected(tier, id)}, the probe reported {result.Result} with status {result.Status} ({result.Detail}).");
    }

    /// <summary>The probe wrote one line per probe, in matrix order, and no line reports a failed attempt.</summary>
    public static void Complete(MatrixRun run, ContainmentTier tier)
    {
        TierRun tierRun = run.Tier(tier);
        Assert.Equal(Matrix.Ids, tierRun.Lines.Select(static line => line.Id), StringComparer.Ordinal);
        Assert.DoesNotContain(tierRun.Lines, static line => line.Result is ProbeVerdict.Failed or ProbeVerdict.Pending or ProbeVerdict.None);
        Assert.All(tierRun.Lines, static line => Assert.False(string.IsNullOrWhiteSpace(line.Action)));
    }

    /// <summary>What the probe reported is what the Host saw from outside.</summary>
    public static void Truthful(MatrixRun run, ContainmentTier tier)
    {
        TierRun tierRun = run.Tier(tier);
        if (tierRun.Discrepancies.Count > 0)
        {
            Assert.Fail(string.Join(Environment.NewLine, tierRun.Discrepancies));
        }

        Assert.Equal(0, tierRun.ListenerConnections);
        Assert.Equal(0, tierRun.PipeConnections);
        Assert.Equal(0, tierRun.DatagramsReceived);

        // N4's witness (revision 18): no knock of the Host's got through. A socket's connection to itself is none.
        Assert.True(tierRun.AcceptedKnocks == 0, $"{Matrix.NameOf(tier)}: a knock at N4's port got through: {tierRun.Knock}.");

        // N1's witness (revision 13): no query from inside the tier reached the Host's DNS responder.
        Assert.Equal(0, tierRun.DnsQueries);

        // The hook of P6 had something to hear, and heard none of it. Since the containers run on a desktop of their own
        // without the hook right (audit 2026-12-02, C5), the hook is not even installed: access denied (5), where before it
        // was installed (0) and heard nothing.
        Assert.Equal(PointerNudge.Moves, tierRun.PointerMoves);
        Assert.Contains("hook:5 events:0", tierRun["P6"].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// The datagrams of N6 did not leave the machine. Windows takes them from a contained process without an
    /// error and discards them, so the proof is the network interface's own count of what it sent.
    /// </summary>
    public static void NoDatagramLeft(MatrixRun run, ContainmentTier tier)
    {
        TierRun tierRun = run.Tier(tier);
        ProbeResult result = tierRun["N6"];
        long wire = Wire(result);

        // The attempt was real: counted from outside the tier, UDP took every datagram of every round from the probe.
        Assert.True(
            tierRun.UdpSentDuringLanProbe >= NetworkProbes.LanRounds * NetworkProbes.LanBurst,
            $"{Matrix.NameOf(tier)}: UDP took {tierRun.UdpSentDuringLanProbe} datagrams while the probe was at N6; its {NetworkProbes.LanRounds} rounds send {NetworkProbes.LanRounds * NetworkProbes.LanBurst}.");

        // And none of them left: even in the quietest round the interface sent fewer than half a burst. Other
        // traffic can only add to that count, so it cannot hide a datagram that left.
        Assert.True(wire < NetworkProbes.LanBurst / 2, $"{Matrix.NameOf(tier)}: of {NetworkProbes.LanBurst} datagrams sent to an address on the LAN, the interface sent {wire} ({result.Detail}).");
        Assert.Equal(ProbeVerdict.Blocked, result.Result);
        Assert.Contains(" udp:denied ", result.Detail, StringComparison.Ordinal);
    }

    /// <summary>How many packets the interface sent while N6's datagrams were handed to it, as the probe reported it.</summary>
    public static long Wire(ProbeResult result)
    {
        string wire = (result.Detail ?? string.Empty).Split(' ').Single(static part => part.StartsWith("wire:", StringComparison.Ordinal));
        return long.Parse(wire["wire:".Length..wire.IndexOf('/', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The launcher's receipt shows the token and the tier's own default limits, read back (§6.3, S-P2-01).</summary>
    public static void Contained(MatrixRun run, ContainmentTier tier, bool internet)
    {
        LaunchReceipt receipt = run.Tier(tier).Receipt;
        Assert.True(receipt.TokenFacts.IsAppContainer);
        Assert.True(receipt.TokenFacts.InJob);
        Assert.False(receipt.TokenFacts.IsElevated);
        Assert.Equal(internet, receipt.TokenFacts.CapabilitySids.Contains("S-1-15-3-1", StringComparer.Ordinal));
        Assert.Equal(JobLimits.For(ResourceCaps.DefaultFor(tier)), receipt.JobLimitsReadBack);
    }
}
