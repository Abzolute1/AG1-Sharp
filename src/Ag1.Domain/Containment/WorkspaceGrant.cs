using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// A directory the user has granted as a workspace (design spec P2.4 contract 3). The grant is two inheritable
/// access-control entries on the root, one per capability SID, and the workspace's AppContainer profiles, one per tier and one for
/// the write tier's verifiers (audit 2026-12-02, C1).
/// </summary>
/// <param name="WorkspaceId">The workspace; the capability and profile names are derived from it.</param>
/// <param name="RootPath">The final path of the root directory.</param>
/// <param name="VolumeSerial">The serial number of the volume the root is on.</param>
/// <param name="FileId">The 128-bit file id of the root; with the serial it is the root's identity.</param>
/// <param name="ReadSid">The capability SID that lists and reads; it executes nothing in the workspace (audit 2026-12-02, C10).</param>
/// <param name="WriteSid">The capability SID that modifies.</param>
/// <param name="ProfileName">
/// The stem of the workspace's AppContainer profile names, <see cref="CapabilityNames.Profile"/>; before audit 2026-12-02 (C1)
/// the one profile every tier ran in.
/// </param>
/// <param name="PreGrantSddl">The root's security descriptor before the grant; revoke must restore it exactly.</param>
public sealed record WorkspaceGrant(
    WorkspaceId WorkspaceId,
    string RootPath,
    ulong VolumeSerial,
    UInt128 FileId,
    string ReadSid,
    string WriteSid,
    string ProfileName,
    string PreGrantSddl);
