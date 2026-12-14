using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Windows.Win32;
using Windows.Win32.Security;

namespace Ag1.Cli.Setup;

/// <summary>
/// The installation's entry on <c>contained\</c> (design spec S-P3-32; plan revision 130, design notes
/// H9): read and execute for the toolchain capability, inherited by everything below, which the Host checks at its start and
/// never adds. Uninstall removes it with the folder.
/// </summary>
internal static class ContainedAccess
{
    /// <summary>The toolchain capability's name, <c>CapabilityNames.Toolchain</c> of <c>Ag1.Domain</c>, which this client does not reference.</summary>
    public const string ToolchainCapability = "ag1s.toolchain.r";

    /// <summary>The SID Windows derives for the toolchain capability.</summary>
    public static unsafe string ToolchainSid()
    {
        if (!PInvoke.DeriveCapabilitySidsFromName(ToolchainCapability, out PSID* groups, out uint groupCount, out PSID* sids, out uint count) || count != 1)
        {
            throw new InvalidOperationException($"Windows did not derive one SID for the capability '{ToolchainCapability}' ({Marshal.GetLastPInvokeError()}).");
        }

        try
        {
            return new SecurityIdentifier((nint)sids[0].Value).Value;
        }
        finally
        {
            Free(groups, groupCount);
            Free(sids, count);
        }
    }

    /// <summary>Adds the entry to <paramref name="directory"/>, where it is not there already.</summary>
    public static void Allow(string directory)
    {
        var info = new DirectoryInfo(directory);
        var identity = new SecurityIdentifier(ToolchainSid());
        DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    /// <summary>Each SID and the array itself were allocated on the local heap, which <see cref="Marshal.FreeHGlobal"/> frees.</summary>
    private static unsafe void Free(PSID* sids, uint count)
    {
        if (sids is null)
        {
            return;
        }

        for (uint index = 0; index < count; index++)
        {
            Marshal.FreeHGlobal((nint)sids[index].Value);
        }

        Marshal.FreeHGlobal((nint)sids);
    }
}
