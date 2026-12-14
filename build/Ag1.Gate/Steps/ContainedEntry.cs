using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Testing.Manifest;

namespace Ag1.Gate.Steps;

/// <summary>
/// Gives the published installation's <c>contained\</c> directory the toolchain capability's read-and-execute
/// entry where it is missing, as an installer would (design spec revision 19, S-P3-32): the Host only checks it.
/// The entry is recorded in the test manifest before it is added and removed again when the step ends; an entry
/// that was already there is left as it is. The capability's SID comes from the published probe.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ContainedEntry
{
    private const FileSystemRights ReadAndExecute = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;
    private const AccessControlSections Descriptor = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;

    private readonly string _directory;
    private readonly string _sid;
    private bool _added;

    private ContainedEntry(string directory, string sid)
    {
        _directory = directory;
        _sid = sid;
    }

    /// <summary>Makes sure the entry is on <paramref name="directory"/>, adding it if it is not.</summary>
    public static async Task<ContainedEntry> EnsureAsync(GateContext context, string directory, CancellationToken cancellationToken)
    {
        CommandResult derived = await context.RunAsync(
            new CommandSpec(ProbePublishStep.ProbePath(context), ["toolchain-sid"], "toolchain-sid"),
            cancellationToken).ConfigureAwait(false);
        string? sid = derived.Output.Split('\n').Select(static line => line.Trim()).LastOrDefault(static line => line.StartsWith("S-1-15-3-", StringComparison.Ordinal));
        if (derived.ExitCode != 0 || sid is null)
        {
            throw new InvalidOperationException($"ag1s-probe toolchain-sid exited {derived.ExitCode} without a capability SID");
        }

        var entry = new ContainedEntry(directory, sid);
        entry.AddIfMissing();
        return entry;
    }

    /// <summary>Removes the entry if this step added it. Safe to call twice.</summary>
    public void RemoveIfAdded()
    {
        if (!_added)
        {
            return;
        }

        var info = new DirectoryInfo(_directory);
        DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
        security.PurgeAccessRules(new SecurityIdentifier(_sid));
        info.SetAccessControl(security);
        TestManifest.Revoked(_directory, [_sid]);
        _added = false;
    }

    private void AddIfMissing()
    {
        var info = new DirectoryInfo(_directory);
        var identity = new SecurityIdentifier(_sid);
        DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
        bool present = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(rule => rule.IdentityReference == identity && rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & ReadAndExecute) == ReadAndExecute);
        if (present)
        {
            return;
        }

        TestManifest.Granting(_directory, [_sid], info.GetAccessControl(Descriptor).GetSecurityDescriptorSddlForm(Descriptor));
        security.AddAccessRule(new FileSystemAccessRule(identity, ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(security);
        _added = true;
    }
}
