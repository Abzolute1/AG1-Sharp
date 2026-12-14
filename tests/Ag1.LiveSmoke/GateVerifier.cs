using Ag1.Contracts.Ipc;
using Ag1.Host.Pipes;
using Ag1.Security.Windows.Ipc;

namespace Ag1.LiveSmoke;

/// <summary>
/// Who is an owner of the gate's Host: only a client in the gate's own process, which is the gate's <see cref="GateClient"/>. The
/// installed Host gives the role to the installed <c>ag1s.exe</c> at a console; the gate has none, and no other process may steer
/// the Host it runs. Anyone else who connects gets the automation role.
/// </summary>
internal sealed class GateVerifier : IClientVerifier
{
    public RoleDecision Decide(string requestedRole, ConnectedClient? client) =>
        !string.Equals(requestedRole, IpcProtocol.OwnerRole, StringComparison.Ordinal) ? new RoleDecision(requestedRole, null)
        : client?.ProcessId == Environment.ProcessId ? RoleDecision.Owner
        : RoleDecision.Refused("only the live smoke gate's own client is an owner of its Host");
}
