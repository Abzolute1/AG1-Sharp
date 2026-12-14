using Ag1.Host.Pipes;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Cli.Tests.Support;

/// <summary>A Host that believes no client to be an owner, as it believes none that is not its installed executable at a console.</summary>
internal sealed class AutomationOnlyVerifier : IClientVerifier
{
    public RoleDecision Decide(string requestedRole, ConnectedClient? client) => RoleDecision.Refused("the client is not the installed ag1s.exe or ag1s-desktop.exe beside the Host");
}
