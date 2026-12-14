using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>workspace_grants</c> projection (design spec P2.4 contract 8).</summary>
public sealed record WorkspaceGrantRow(
    WorkspaceId WorkspaceId,
    string RootPath,
    string VolumeSerial,
    string FileId,
    string ReadSid,
    string WriteSid,
    string ProfileName,
    string PreGrantSddl,
    GrantState State,
    Seq GrantedSeq,
    Seq? RevokedSeq)
{
    /// <summary>The grant as the domain describes it.</summary>
    public WorkspaceGrant ToGrant() => new(
        WorkspaceId,
        RootPath,
        Convert.ToUInt64(VolumeSerial, 16),
        UInt128.Parse(FileId, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture),
        ReadSid,
        WriteSid,
        ProfileName,
        PreGrantSddl);
}
