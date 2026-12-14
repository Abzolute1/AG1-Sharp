using Ag1.Host.Pipes;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Host.Tests.Support;

/// <summary>Gives every client the role it asks for, so that a test decides what it is by what it asks.</summary>
internal sealed class FixedVerifier : IClientVerifier
{
    public RoleDecision Decide(string requestedRole, ConnectedClient? client) => new(requestedRole, null);
}
