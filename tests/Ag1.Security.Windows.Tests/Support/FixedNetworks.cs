using Ag1.Security.Windows.Network;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// A network classification and a list of loopback exemptions a test states, in the place of what Windows says
/// about this machine.
/// </summary>
internal sealed class FixedNetworks(NetworkClasses classes) : INetworkClassifier
{
    /// <summary>How many times the launcher asked for the classification.</summary>
    public int Asked { get; private set; }

    /// <summary>How many times the launcher asked for the loopback exemptions.</summary>
    public int ExemptionsAsked { get; private set; }

    /// <summary>The containers exempt from loopback isolation; null when Windows would not say.</summary>
    public IReadOnlyCollection<string>? Exempt { get; set; } = [];

    public NetworkClasses Classify()
    {
        Asked++;
        return classes;
    }

    public IReadOnlyCollection<string>? LoopbackExemptContainers()
    {
        ExemptionsAsked++;
        return Exempt;
    }
}
