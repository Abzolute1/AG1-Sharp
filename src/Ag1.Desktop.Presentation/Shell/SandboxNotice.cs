using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the sidebar says, quietly, when Windows is running short of room for new sandboxes in this sign-in (<c>host.status</c>'s
/// sandboxes, 2026-12-03): nothing while there is room; a muted line when many have run; a plain sentence when Windows has no room
/// left, since a new folder then cannot run commands. Each carries the background service's own words for the tooltip.
/// </summary>
/// <param name="Line">The one line the sidebar shows.</param>
/// <param name="IsProblem">Whether it stops something now: said in the reading colour with a small outline mark.</param>
/// <param name="Detail">The background service's full words, for the tooltip and a screen reader.</param>
public sealed record SandboxNotice(string Line, bool IsProblem, string Detail)
{
    /// <summary>The notice for <paramref name="status"/>; null while there is room, or when the background service did not say.</summary>
    public static SandboxNotice? Of(HostStatusBody? status) => status?.Sandboxes switch
    {
        { State: HostSandboxStates.Full } full => new(
            "No room for new folders until you sign out of Windows",
            IsProblem: true,
            full.Detail ?? "Windows has no room left for new sandboxes. Signing out of Windows and back in, or restarting, frees the room."),
        { State: HostSandboxStates.Many } many => new(
            "You have opened many folders since you signed in to Windows; signing out and back in frees them",
            IsProblem: false,
            many.Detail ?? "Windows frees the sandboxes of the folders you opened only when you sign out."),
        _ => null,
    };
}
