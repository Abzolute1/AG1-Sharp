using Ag1.Contracts.Ipc;

namespace Ag1.Host.Pipes;

/// <summary>The role a connection was given and, when it asked for the owner role and did not get it, why.</summary>
/// <param name="Role">The role.</param>
/// <param name="Reason">Which condition of the owner role failed; null when the client got what it asked for.</param>
internal sealed record RoleDecision(string Role, string? Reason)
{
    /// <summary>The owner role.</summary>
    public static RoleDecision Owner { get; } = new(IpcProtocol.OwnerRole, null);

    /// <summary>The automation role, as asked for.</summary>
    public static RoleDecision Automation { get; } = new(IpcProtocol.AutomationRole, null);

    /// <summary>The automation role for a client that asked for the owner role, with the condition that failed.</summary>
    public static RoleDecision Refused(string reason) => new(IpcProtocol.AutomationRole, reason);
}
