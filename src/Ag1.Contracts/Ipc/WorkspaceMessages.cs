using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary><c>workspace.grant</c>.</summary>
public sealed record WorkspaceGrantBody(string Path);

/// <summary>Names a workspace.</summary>
public sealed record WorkspaceRefBody(WorkspaceId WorkspaceId);

/// <summary>A granted workspace.</summary>
public sealed record WorkspaceInfoBody(WorkspaceId WorkspaceId, string RootPath);

/// <summary>The response of <c>workspace.list</c>.</summary>
/// <param name="Workspaces">The granted workspaces.</param>
/// <param name="Toolchains">The toolchain directories granted read-only to every tier (plan revision 85, C30); absent when none is.</param>
public sealed record WorkspaceListBody(IReadOnlyList<WorkspaceInfoBody> Workspaces, IReadOnlyList<string>? Toolchains = null);
