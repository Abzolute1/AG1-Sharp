using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What a newly opened connection read before the shell shows it: the sessions and the pages (C30, C31).</summary>
/// <param name="Connection">The connection.</param>
/// <param name="Sessions">The sessions the Host listed.</param>
/// <param name="Workspaces">The Workspaces page, read.</param>
/// <param name="Mode">The policy's mode, read.</param>
/// <param name="Models">The Models page, read.</param>
internal sealed record ShellOpening(HostConnection Connection, IReadOnlyList<SessionItem> Sessions, Pages.WorkspacesViewModel Workspaces, Pages.ModeViewModel Mode, Pages.ModelsViewModel Models);
