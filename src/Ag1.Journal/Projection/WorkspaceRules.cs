using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the workspace-stream events of journal schema 2 (design spec P2.4 contract 8): a
/// workspace is granted once and revoked once, a toolchain directory has at most one active grant, and a
/// contained launch is recorded only for a workspace whose grant is in force.
/// </summary>
internal static class WorkspaceRules
{
    private const string CapabilitySidPrefix = "S-1-15-3-";

    public static void Apply(EventPayload payload, in EventContext context, JournalTables tables)
    {
        if (!context.Stream.TryGetWorkspaceId(out WorkspaceId workspaceId))
        {
            throw Reject.Precondition("Workspace events belong on a workspace stream.");
        }

        switch (payload)
        {
            case WorkspaceGranted granted:
                Grant(granted, workspaceId, context, tables);
                break;
            case WorkspaceRevoked:
                if (!tables.WorkspaceGrants.TryRevoke(workspaceId, context.Seq))
                {
                    throw Reject.Precondition($"Workspace {workspaceId} has no active grant to revoke.");
                }

                break;
            case ToolchainGranted granted:
                GrantToolchain(granted, workspaceId, context, tables);
                break;
            case ToolchainRevoked revoked:
                if (!tables.ToolchainGrants.TryRevoke(revoked.Path, context.Seq))
                {
                    throw Reject.Precondition($"'{revoked.Path}' has no active toolchain grant to revoke.");
                }

                break;
            case ContainmentLaunched launched:
                Launched(launched, workspaceId, context, tables);
                break;
            case ContainmentExited exited:
                Exited(exited, workspaceId, tables);
                break;
            default:
                throw Reject.Precondition($"'{EventRegistry.DescriptorOf(payload).Type}' is not a workspace event.");
        }
    }

    /// <summary>
    /// A grant at the stage <c>pending</c>, or one written before stages, enters the projection as in force; at the stage
    /// <c>verified</c> it names the grant in force exactly, and changes nothing (audit 2026-12-02, C7: the Host rolls back at
    /// its start a grant whose last record is still pending).
    /// </summary>
    private static void Grant(WorkspaceGranted granted, WorkspaceId workspaceId, in EventContext context, JournalTables tables)
    {
        if (granted.Stage is not (null or WorkspaceGranted.Pending or WorkspaceGranted.Verified)
            || granted.TraverseFolders?.Any(static folder => folder.Length == 0) == true
            || granted.HardLinkedFiles < 0)
        {
            throw Reject.InvalidPayload($"The grant of workspace {workspaceId} is malformed.");
        }

        if (string.Equals(granted.Stage, WorkspaceGranted.Verified, StringComparison.Ordinal))
        {
            WorkspaceGrantRow active = tables.WorkspaceGrants.Find(workspaceId) is { State: GrantState.Active } row ? row : throw Reject.Precondition($"Workspace {workspaceId} has no grant in force to verify.");
            bool same = string.Equals(active.RootPath, granted.RootPath, StringComparison.Ordinal)
                && string.Equals(active.VolumeSerial, granted.VolumeSerial, StringComparison.Ordinal)
                && string.Equals(active.FileId, granted.FileId, StringComparison.Ordinal)
                && string.Equals(active.ReadSid, granted.ReadSid, StringComparison.Ordinal)
                && string.Equals(active.WriteSid, granted.WriteSid, StringComparison.Ordinal);
            if (!same)
            {
                throw Reject.Precondition($"The verification of workspace {workspaceId} names another grant than the one in force.");
            }

            return;
        }

        if (tables.WorkspaceGrants.Find(workspaceId) is not null)
        {
            throw Reject.AlreadyExists($"The grant of workspace {workspaceId}");
        }

        bool wellFormed =
            granted.RootPath.Length > 0
            && granted.PreGrantSddl.Length > 0
            && IsLowerHex(granted.VolumeSerial, 16)
            && IsLowerHex(granted.FileId, 32)
            && IsCapabilitySid(granted.ReadSid)
            && IsCapabilitySid(granted.WriteSid)
            && !string.Equals(granted.ReadSid, granted.WriteSid, StringComparison.Ordinal)
            && string.Equals(granted.ProfileName, CapabilityNames.Profile(workspaceId), StringComparison.Ordinal);
        if (!wellFormed)
        {
            throw Reject.InvalidPayload($"The grant of workspace {workspaceId} is malformed.");
        }

        tables.WorkspaceGrants.Insert(new WorkspaceGrantRow(
            workspaceId,
            granted.RootPath,
            granted.VolumeSerial,
            granted.FileId,
            granted.ReadSid,
            granted.WriteSid,
            granted.ProfileName,
            granted.PreGrantSddl,
            GrantState.Active,
            context.Seq,
            RevokedSeq: null));
    }

    /// <summary>
    /// A toolchain grant is recorded on the stream of the workspace it was requested for, but it does not depend
    /// on that workspace being granted, and it outlives it. (The product's own `contained\` directory is not a
    /// toolchain grant: the installation owns its entry and the Host only checks it, plan revision 19.)
    /// </summary>
    private static void GrantToolchain(ToolchainGranted granted, WorkspaceId workspaceId, in EventContext context, JournalTables tables)
    {
        if (granted.Path.Length == 0 || granted.PreGrantSddl.Length == 0 || !IsCapabilitySid(granted.CapabilitySid))
        {
            throw Reject.InvalidPayload("The toolchain grant is malformed.");
        }

        var row = new ToolchainGrantRow(granted.Path, workspaceId, granted.CapabilitySid, granted.PreGrantSddl, GrantState.Active, context.Seq, RevokedSeq: null);
        if (!tables.ToolchainGrants.TryGrant(row))
        {
            throw Reject.Precondition($"'{granted.Path}' already has an active toolchain grant.");
        }
    }

    private static void Launched(ContainmentLaunched launched, WorkspaceId workspaceId, in EventContext context, JournalTables tables)
    {
        RequireActive(workspaceId, tables);
        bool wellFormed =
            launched.Pid > 0
            && launched.Tier != ContainmentTier.None
            && launched.ExecutablePath.Length > 0
            && launched.Network is null or { Length: > 0 and <= 64 }
            && IsStrictlyAscending(launched.CapabilitySids)
            && HasExecutableIdentity(launched, required: !context.Replaying);
        if (!wellFormed)
        {
            throw Reject.InvalidPayload("The launch record is malformed.");
        }
    }

    /// <summary>
    /// The executable's volume serial, file id and size (§7.8 steps 1 and 7, revision 13, row S-P2-25): all three on
    /// every launch appended now; none on the launches written before, which are only ever replayed.
    /// </summary>
    private static bool HasExecutableIdentity(ContainmentLaunched launched, bool required) =>
        (launched.ExecutableVolumeSerial, launched.ExecutableFileId, launched.ExecutableSize) switch
        {
            (null, null, null) => !required,
            ({ } serial, { } fileId, { } size) => IsLowerHex(serial, 16) && IsLowerHex(fileId, 32) && size >= 0,
            _ => false,
        };

    private static void Exited(ContainmentExited exited, WorkspaceId workspaceId, JournalTables tables)
    {
        if (tables.WorkspaceGrants.Find(workspaceId) is null)
        {
            throw Reject.NotFound($"The grant of workspace {workspaceId}");
        }

        if (exited.Pid <= 0 || exited.PeakJobMemoryBytes < 0 || exited.TotalProcesses < 0)
        {
            throw Reject.InvalidPayload("The exit record is malformed.");
        }
    }

    private static void RequireActive(WorkspaceId workspaceId, JournalTables tables)
    {
        WorkspaceGrantRow grant = tables.WorkspaceGrants.Find(workspaceId) ?? throw Reject.NotFound($"The grant of workspace {workspaceId}");
        if (grant.State != GrantState.Active)
        {
            throw Reject.Precondition($"The grant of workspace {workspaceId} has been revoked.");
        }
    }

    private static bool IsCapabilitySid(string sid) =>
        sid.StartsWith(CapabilitySidPrefix, StringComparison.Ordinal) && sid.Length > CapabilitySidPrefix.Length;

    private static bool IsLowerHex(string text, int length) =>
        text.Length == length && text.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static bool IsStrictlyAscending(IReadOnlyList<string> values)
    {
        for (int index = 1; index < values.Count; index++)
        {
            if (string.CompareOrdinal(values[index - 1], values[index]) >= 0)
            {
                return false;
            }
        }

        return true;
    }
}
