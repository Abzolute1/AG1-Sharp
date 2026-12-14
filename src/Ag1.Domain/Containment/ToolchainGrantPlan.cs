using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// A toolchain grant as prepared, before anything is changed (audit 2026-12-02, C4 and T1): the directory resolved to its
/// final path and passed by the refusal list, its identity read, how contained processes will reach it, and what it adds to
/// their search path. The owner is asked about exactly this; applying it resolves the directory and runs the list again.
/// </summary>
/// <param name="RequestedFor">The workspace stream the grant and its question are journaled on.</param>
/// <param name="Path">The directory's final path.</param>
/// <param name="VolumeSerial">The volume serial of the directory.</param>
/// <param name="FileId">The 128-bit file id of the directory.</param>
/// <param name="Access">Whether an access entry is added, or the directory is already readable by every container.</param>
/// <param name="Role">What the directory is to contained processes: programs, or a package cache read in place.</param>
/// <param name="SearchDirectories">The directories it adds to the contained search path, in order; none for a package cache.</param>
public sealed record ToolchainGrantPlan(
    WorkspaceId RequestedFor,
    string Path,
    ulong VolumeSerial,
    UInt128 FileId,
    ToolchainAccess Access,
    ToolchainRole Role,
    IReadOnlyList<string> SearchDirectories);
