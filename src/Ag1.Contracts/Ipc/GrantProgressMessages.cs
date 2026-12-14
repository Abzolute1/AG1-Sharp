using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>The event <c>workspace.grant.progress</c> (audit 2026-12-02, C7).</summary>
/// <param name="WorkspaceId">The workspace being granted.</param>
/// <param name="Stage"><c>surveying</c>, <c>propagating</c>, <c>verifying</c> or <c>done</c>.</param>
/// <param name="Done">How many files and folders the propagation has reached.</param>
/// <param name="Total">How many there are.</param>
public sealed record WorkspaceGrantProgressBody(WorkspaceId WorkspaceId, string Stage, long Done, long Total);
