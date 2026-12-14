using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// A workspace grant as prepared, before anything is changed (design spec P3.5 batch 3, S-P3-28): the directory
/// resolved to its final path, passed by the refusal list, its identity read, and the id the workspace will have.
/// The owner is asked about exactly this; applying it checks the refusal list and the identity again.
/// </summary>
/// <param name="WorkspaceId">The id chosen for the workspace, so that its stream exists for the question.</param>
/// <param name="RootPath">The directory's final path.</param>
/// <param name="VolumeSerial">The volume serial of the directory.</param>
/// <param name="FileId">The 128-bit file id of the directory.</param>
public sealed record GrantPlan(WorkspaceId WorkspaceId, string RootPath, ulong VolumeSerial, UInt128 FileId);
