namespace Ag1.Security.Windows.Network;

/// <summary>
/// How Windows classes the networks this machine is connected to, by count. The class of a network decides
/// what a process with the internet capability can reach: on a network classed as public, Windows treats the
/// local network as internet (design spec SI-05, blocker B-P2-02). Since plan revision 7 no tier holds that
/// capability and nothing is decided by the classification; it is recorded with every launch of the network
/// tier and with every probe run.
/// </summary>
/// <param name="Public">Connected networks classed as public.</param>
/// <param name="Private">Connected networks classed as private.</param>
/// <param name="Domain">Connected networks classed as domain-authenticated.</param>
/// <param name="Known">False when Windows could not be asked; nothing is assumed then.</param>
internal readonly record struct NetworkClasses(int Public, int Private, int Domain, bool Known = true)
{
    /// <summary>The classification when Windows could not be asked.</summary>
    public static NetworkClasses Unknown => new(0, 0, 0, Known: false);

    /// <summary>A short name for reports: <c>unknown</c>, <c>none</c>, or the classes present, such as <c>public</c> or <c>public+private</c>.</summary>
    public string Label
    {
        get
        {
            if (!Known)
            {
                return "unknown";
            }

            string[] present = [.. new[] { (Public, "public"), (Private, "private"), (Domain, "domain") }.Where(static one => one.Item1 > 0).Select(static one => one.Item2)];
            return present.Length == 0 ? "none" : string.Join('+', present);
        }
    }
}
