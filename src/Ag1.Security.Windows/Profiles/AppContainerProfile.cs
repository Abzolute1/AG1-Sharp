using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace Ag1.Security.Windows.Profiles;

/// <summary>
/// The lifecycle of an AppContainer profile. A process cannot be created in an AppContainer whose profile does
/// not exist (design spec §3.4 FE-2), so a workspace grant creates one and a revoke deletes it.
/// </summary>
internal static class AppContainerProfile
{
    private const int BadEnvironment = unchecked((int)0x8007000A);
    private const int AlreadyExists = unchecked((int)0x800700B7);
    private const string MappingsKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Mappings";

    /// <summary>Creates the profile when it does not exist and returns its SID. Safe to call again.</summary>
    public static string Ensure(string name) => Ensure(name, Create);

    internal static string Ensure(string name, Func<string, (int Status, string? Sid)> create)
    {
        // The first registration in a newly provisioned Windows profile can fail with
        // ERROR_BAD_ENVIRONMENT. Repeat only that call, once, with the same restricted
        // profile name. A second failure still stops the launch.
        (int status, string? sid) = create(name);
        if (status == BadEnvironment)
        {
            (status, sid) = create(name);
        }

        if (status == AlreadyExists)
        {
            return SidOf(name);
        }

        return status == 0 && sid is not null ? sid : throw Failure("CreateAppContainerProfile", name, status);
    }

    private static (int Status, string? Sid) Create(string name)
    {
        HRESULT result = PInvoke.CreateAppContainerProfile(name, name, "AG1 Sharp workspace container", default, out PSID sid);
        return (result.Value, result.Failed ? null : TakeText(sid));
    }

    /// <summary>The SID the profile has or would have. Does not create anything.</summary>
    public static string SidOf(string name)
    {
        HRESULT result = PInvoke.DeriveAppContainerSidFromAppContainerName(name, out PSID sid);
        return result.Failed ? throw Failure("DeriveAppContainerSidFromAppContainerName", name, result.Value) : TakeText(sid);
    }

    /// <summary>Whether the profile is registered for the current user.</summary>
    public static bool Exists(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(MappingsKey + @"\" + SidOf(name), writable: false);
        return key is not null;
    }

    /// <summary>Deletes the profile and its package directory. Does nothing when it does not exist.</summary>
    public static void Delete(string name)
    {
        if (!Exists(name))
        {
            return;
        }

        HRESULT result = PInvoke.DeleteAppContainerProfile(name);
        if (result.Failed)
        {
            throw Failure("DeleteAppContainerProfile", name, result.Value);
        }
    }

    /// <summary>The names of the profiles registered for the current user that start with <paramref name="prefix"/>.</summary>
    public static IReadOnlyList<string> RegisteredNames(string prefix)
    {
        var names = new List<string>();
        using RegistryKey? mappings = Registry.CurrentUser.OpenSubKey(MappingsKey, writable: false);
        if (mappings is null)
        {
            return names;
        }

        foreach (string sid in mappings.GetSubKeyNames())
        {
            using RegistryKey? profile = mappings.OpenSubKey(sid, writable: false);
            if (profile?.GetValue("Moniker") is string moniker && moniker.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                names.Add(moniker);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static unsafe string TakeText(PSID sid)
    {
        try
        {
            return SafeSid.ToText(sid);
        }
        finally
        {
            PInvoke.FreeSid(sid);
        }
    }

    private static ContainmentException Failure(string function, string name, int result) =>
        new(ErrorCodes.ContainmentProfileFailed, string.Create(CultureInfo.InvariantCulture, $"{function} failed for profile '{name}' with 0x{result:X8}."));
}
