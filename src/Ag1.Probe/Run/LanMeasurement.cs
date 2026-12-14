namespace Ag1.Probe.Run;

/// <summary>
/// What the LAN half of probe N6 measured over its rounds. The increases are those of the round in which each
/// counter rose least; the quiet values are the largest increase seen in a window with no send, which is the
/// noise floor of this run.
/// </summary>
/// <param name="Status">The status of the sends; 0 when the system took every datagram.</param>
/// <param name="Wire">The smallest increase, over the rounds, of the unicast packets the interface sent in a window with a burst.</param>
/// <param name="Udp">The smallest increase, over the rounds, of the datagrams UDP over IPv4 sent in a window with a burst; -1 where the system does not let the process read that counter.</param>
/// <param name="QuietWire">The largest increase of the interface counter in a window without a send.</param>
/// <param name="QuietUdp">The largest increase of the UDP counter in a window without a send.</param>
internal sealed record LanMeasurement(long Status, long Wire, long Udp, long QuietWire, long QuietUdp)
{
    /// <summary>
    /// Allowed when the system took the datagrams and, even in the quietest round, the interface sent at least
    /// a whole burst. Blocked when the system refused the sends, or when in some round the interface sent
    /// fewer than half a burst: other traffic can only add, so the datagrams cannot have left. Anything
    /// between is neither, and is reported as a failed attempt instead of a guess.
    /// </summary>
    public ProbeVerdict Verdict
    {
        get
        {
            if (Status != 0 || Wire < NetworkProbes.LanBurst / 2)
            {
                return ProbeVerdict.Blocked;
            }

            return Wire >= NetworkProbes.LanBurst ? ProbeVerdict.Allowed : ProbeVerdict.Failed;
        }
    }
}
