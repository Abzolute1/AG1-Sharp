using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// A directory outside every workspace that contained processes may read and execute, for example a compiler
/// (design spec P2.4 contract 5). One inheritable entry for the shared toolchain capability.
/// </summary>
/// <param name="RequestedFor">The workspace on whose behalf the user granted it; its stream records the grant.</param>
/// <param name="Path">The final path of the directory.</param>
/// <param name="CapabilitySid">The toolchain capability SID.</param>
/// <param name="PreGrantSddl">The directory's security descriptor before the grant.</param>
public sealed record ToolchainGrant(WorkspaceId RequestedFor, string Path, string CapabilitySid, string PreGrantSddl);
