using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// Whether a directory may become a toolchain, and how containers will reach it (audit 2026-12-02, T1, C4 and C9). A
/// directory inside Program Files is never changed: it is granted only when every container can already read and execute
/// it, and the grant records it. Anywhere else the toolchain capability gets one inheritable entry, which a tree that holds
/// credentials never gets, since every container of every workspace could then read them.
/// </summary>
internal static class ToolchainGrants
{
    /// <summary>How containers will reach <paramref name="target"/> if it is granted.</summary>
    /// <exception cref="GrantRefusedException">It may not be granted; the message says why and, for a credential, names the file.</exception>
    public static ValueTask<ToolchainAccess> RequireGrantableAsync(GrantTarget target, GrantEnvironment environment)
    {
        (GrantRefusal refusal, bool inProgramFiles) = GrantRules.CheckToolchain(target, environment);
        if (refusal == GrantRefusal.HoldsCredentials)
        {
            string named = GrantRules.CredentialFileWithin(target.Path, environment)
                ?? environment.CredentialDirectories.FirstOrDefault(place => GrantRules.IsOrIsInside(place, target.Path) || GrantRules.IsOrIsInside(target.Path, place))
                ?? target.Path;
            throw new GrantRefusedException(refusal, $"'{target.Path}' cannot be a toolchain: it is or holds '{named}', where credentials are kept, and every container of every workspace could read it. Grant the directory that holds the programs or the packages instead.");
        }

        if (refusal != GrantRefusal.None)
        {
            throw new GrantRefusedException(refusal, $"'{target.Path}' cannot be a toolchain: {refusal}.");
        }

        if (inProgramFiles)
        {
            string sid = CapabilitySids.Derive(CapabilityNames.Toolchain);
            return DirectoryAcl.ContainersMayRead(target.Path, sid)
                ? ValueTask.FromResult(ToolchainAccess.AlreadyReadable)
                : throw new GrantRefusedException(
                    GrantRefusal.SystemDirectory,
                    $"Containers cannot read '{target.Path}': its installer gave no read access to app containers, and AG1 Sharp never changes access in Program Files. "
                    + $"An administrator can let the containers read it with:  icacls \"{target.Path}\" /grant \"*{sid}:(OI)(CI)(RX)\"  and then grant it again.");
        }

        (long count, string? credentials) = target.Survey(lookForCredentials: true);
        if (credentials is not null)
        {
            throw new GrantRefusedException(GrantRefusal.HoldsCredentials, $"'{target.Path}' cannot be a toolchain: '{credentials}' holds credentials, and every container of every workspace could read it.");
        }

        return GrantRules.CheckSize(count) == GrantRefusal.TooLarge
            ? throw new GrantRefusedException(GrantRefusal.TooLarge, $"'{target.Path}' holds more than {GrantTarget.MaxEntries} files and directories; grant a subdirectory of it instead.")
            : ValueTask.FromResult(ToolchainAccess.AccessEntry);
    }
}
