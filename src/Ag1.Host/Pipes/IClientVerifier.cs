using Ag1.Security.Windows.Ipc;

namespace Ag1.Host.Pipes;

/// <summary>Decides which role a new connection gets (design spec §7.5).</summary>
internal interface IClientVerifier
{
    /// <summary>The role for a client that asked for <paramref name="requestedRole"/>: that role, or less, with the reason when it is less.</summary>
    /// <param name="requestedRole">What the client's hello asked for.</param>
    /// <param name="client">The client's process as captured when the connection was accepted; null when it could not be.</param>
    RoleDecision Decide(string requestedRole, ConnectedClient? client);
}
