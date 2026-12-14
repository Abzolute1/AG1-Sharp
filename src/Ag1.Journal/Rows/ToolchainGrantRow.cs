using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>toolchain_grants</c> projection (design spec P2.4 contract 8).</summary>
public sealed record ToolchainGrantRow(
    string Path,
    WorkspaceId WorkspaceId,
    string CapabilitySid,
    string PreGrantSddl,
    GrantState State,
    Seq GrantedSeq,
    Seq? RevokedSeq)
{
    /// <summary>The grant as the domain describes it.</summary>
    public ToolchainGrant ToGrant() => new(WorkspaceId, Path, CapabilitySid, PreGrantSddl);
}
