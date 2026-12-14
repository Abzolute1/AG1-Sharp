namespace Ag1.Security.Windows.Network;

/// <summary>
/// Asks the operating system how it classes the connected networks, and which AppContainers it lets past its
/// network isolation.
/// </summary>
internal interface INetworkClassifier
{
    /// <summary>The classes of the networks connected right now; <see cref="NetworkClasses.Unknown"/> when the system cannot be asked.</summary>
    NetworkClasses Classify();

    /// <summary>
    /// The SIDs, in string form, of the AppContainers that Windows exempts from loopback isolation right now
    /// (design spec revision 32, row S-P2-05); null when the system cannot be asked.
    /// </summary>
    IReadOnlyCollection<string>? LoopbackExemptContainers();
}
