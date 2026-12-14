using Ag1.Contracts.Ipc;

namespace Ag1.Host.Pipes;

/// <summary>
/// The owner role's five conditions (design spec §7.5, revision 19, S-P3-43 and B-P3-03; plan revision 82,
/// design notes C27), in the order they are checked: the cheap ones first, the client's presence last,
/// because for <c>ag1s.exe</c> it starts a helper process. Every condition is established by the Host, and offline changes
/// none of them.
/// </summary>
internal static class OwnerRule
{
    /// <summary>Which of the installed clients a connection's image is.</summary>
    internal enum Client
    {
        /// <summary>Neither.</summary>
        Neither,

        /// <summary>The command-line client, <c>ag1s.exe</c>.</summary>
        Cli,

        /// <summary>The desktop, <c>ag1s-desktop.exe</c> (C27).</summary>
        Desktop,
    }

    /// <summary>The conditions, each answered only when the ones before it hold.</summary>
    /// <param name="Identified">Whether the client's process was captured when the connection was accepted.</param>
    /// <param name="InstalledClient">Which installed client the image is, by the volume serial and file id of the files the Host holds.</param>
    /// <param name="ClientSession">The client's Windows session, from the pipe.</param>
    /// <param name="HostSession">The Host's Windows session.</param>
    /// <param name="IsTheConnectedProcess">Whether the captured process was created before the connection and still runs.</param>
    /// <param name="HasConsoleWindow">Whether the client's console has a window, as a helper found out; asked of <c>ag1s.exe</c> only.</param>
    /// <param name="HasSeenWindow">Whether the client shows a window a person can see (C27); asked of the desktop only.</param>
    internal sealed record Evidence(
        bool Identified,
        Func<Client> InstalledClient,
        int ClientSession,
        int HostSession,
        Func<bool> IsTheConnectedProcess,
        Func<bool> HasConsoleWindow,
        Func<bool> HasSeenWindow);

    /// <summary>The role for a client that asked for <paramref name="requestedRole"/>.</summary>
    public static RoleDecision Decide(string requestedRole, Evidence evidence)
    {
        if (!string.Equals(requestedRole, IpcProtocol.OwnerRole, StringComparison.Ordinal))
        {
            return RoleDecision.Automation;
        }

        if (!evidence.Identified)
        {
            return RoleDecision.Refused("the Host could not identify the client's process");
        }

        Client client = evidence.InstalledClient();
        if (client == Client.Neither)
        {
            return RoleDecision.Refused($"the client is not the installed {HostEnvironment.CliExecutable} or {HostEnvironment.DesktopExecutable} beside the Host");
        }

        if (evidence.ClientSession == 0 || evidence.ClientSession != evidence.HostSession)
        {
            return RoleDecision.Refused("the client runs in another Windows session than the Host");
        }

        if (!evidence.IsTheConnectedProcess())
        {
            return RoleDecision.Refused("the client's process is not the one that opened the connection");
        }

        return client == Client.Desktop
            ? evidence.HasSeenWindow() ? RoleDecision.Owner : RoleDecision.Refused("the desktop has no window a person can see")
            : evidence.HasConsoleWindow() ? RoleDecision.Owner : RoleDecision.Refused("the client's console has no window");
    }
}
