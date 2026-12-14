using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Profiles;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The directory that holds the executables AG1 Sharp itself runs inside containers: the tool host and the
/// probe. A container sees nothing of the user's profile, so this one directory carries a read-and-execute
/// entry for the toolchain capability. The installation owns that entry (design spec revision 19, S-P3-32):
/// the installer adds it and the uninstaller removes it; the Host only checks it and never changes an access list
/// on its own.
/// </summary>
public static class ContainedExecutables
{
    private const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    /// <summary>The SID the entry is for: the toolchain capability's.</summary>
    public static string Sid => CapabilitySids.Derive(CapabilityNames.Toolchain);

    /// <summary>The command that adds the entry to <paramref name="directory"/>, for whoever installs AG1 Sharp by hand.</summary>
    public static string GrantCommand(string directory) => $"icacls \"{directory}\" /grant \"*{Sid}:(OI)(CI)(RX)\"";

    /// <summary>
    /// Checks that containers can read <paramref name="directory"/>: it is a directory, it is not a link and is
    /// not reached through one, and an explicit entry lets the toolchain capability read and execute it and
    /// everything below it.
    /// </summary>
    /// <exception cref="Ag1Exception"><c>AG1-CNT-005</c>, naming the directory and what is wrong with it.</exception>
    public static void Verify(string directory)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        AbsolutePath.Outcome outcome = AbsolutePath.Open(full, FILE_ACCESS_RIGHTS.FILE_LIST_DIRECTORY | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, ShareAll, directory: true, out SafeFileHandle handle);
        handle.Dispose();
        if (outcome == AbsolutePath.Outcome.ReparsePoint)
        {
            throw new Ag1Exception(ErrorCodes.ContainmentSetupFailed, $"'{full}' is a link or is reached through one; the executables that run inside containers must be in a directory of the installation's own.");
        }

        if (outcome != AbsolutePath.Outcome.Opened)
        {
            throw new Ag1Exception(ErrorCodes.ContainmentSetupFailed, $"'{full}' is not a directory the Host can open.");
        }

        if (!DirectoryAcl.AllowsBelow(full, Sid, DirectoryAcl.ReadAndExecute))
        {
            throw new Ag1Exception(ErrorCodes.ContainmentSetupFailed, $"Containers cannot read '{full}'. The installation gives them read access to it; to give it by hand, run: {GrantCommand(full)}");
        }
    }
}
