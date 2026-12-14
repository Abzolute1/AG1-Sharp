using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Security.Windows.Grants;

namespace Ag1.LiveSmoke;

/// <summary>
/// The read-and-execute entry for the toolchain capability on the folder of the gate's contained executables (the tool host and the
/// probe its build put in <c>probe\</c>), which the installer would add for an installed Host. Added for the run when it is missing,
/// as the Host's tests add it to theirs, and taken away again when the run ends.
/// </summary>
internal sealed class ContainedAccess : IDisposable
{
    private readonly string _directory;
    private readonly bool _added;

    private ContainedAccess(string directory, bool added)
    {
        _directory = directory;
        _added = added;
    }

    /// <summary>Makes <paramref name="directory"/> readable to containers for as long as the result is not disposed.</summary>
    public static ContainedAccess Grant(string directory)
    {
        var sid = new SecurityIdentifier(ContainedExecutables.Sid);
        var folder = new DirectoryInfo(directory);
        DirectorySecurity security = folder.GetAccessControl();
        bool present = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .OfType<FileSystemAccessRule>()
            .Any(rule => rule.IdentityReference.Equals(sid) && rule.AccessControlType == AccessControlType.Allow);
        if (!present)
        {
            security.AddAccessRule(Rule(sid));
            folder.SetAccessControl(security);
        }

        return new ContainedAccess(directory, added: !present);
    }

    public void Dispose()
    {
        if (!_added)
        {
            return;
        }

        var folder = new DirectoryInfo(_directory);
        DirectorySecurity security = folder.GetAccessControl();
        security.RemoveAccessRuleSpecific(Rule(new SecurityIdentifier(ContainedExecutables.Sid)));
        folder.SetAccessControl(security);
    }

    private static FileSystemAccessRule Rule(SecurityIdentifier sid) =>
        new(sid, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
}
