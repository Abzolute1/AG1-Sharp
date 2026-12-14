using Ag1.Cli.Setup;
using Microsoft.Win32;

namespace Ag1.Cli.Tests.Setup;

/// <summary>
/// The install test's isolated profile (plan revision 130, design notes H9), on the real registry: its
/// <c>PATH</c> and uninstall entry are written under its own key and the user's own are never touched; its folders are its own.
/// </summary>
public sealed class IsolatedProfileTests : IDisposable
{
    private readonly string _profile = Directory.CreateTempSubdirectory("ag1s-isolated-").FullName;

    private string Key => WindowsSetupMachine.ProfilesKey + "\\" + WindowsSetupMachine.ProfileName(_profile);

    [Fact]
    public void Its_path_and_uninstall_entry_are_under_its_own_key_and_the_users_own_are_unchanged()
    {
        (string? path, bool entry) before = UsersOwn();
        WindowsSetupMachine machine = WindowsSetupMachine.ForProfile(_profile);

        machine.WriteUserPath(@"C:\isolated\bin");
        machine.WriteUninstallEntry(new Dictionary<string, string>(StringComparer.Ordinal) { ["DisplayName"] = "AG1 Sharp" }, new Dictionary<string, int>(StringComparer.Ordinal) { ["NoModify"] = 1 });

        Assert.True(machine.Isolated);
        Assert.Equal(@"C:\isolated\bin", machine.ReadUserPath());
        Assert.True(machine.UninstallEntryExists());
        using (RegistryKey? written = Registry.CurrentUser.OpenSubKey(Key + "\\" + SetupLayout.UninstallKey))
        {
            Assert.Equal("AG1 Sharp", written?.GetValue("DisplayName"));
        }

        Assert.Equal(before, UsersOwn());
        Assert.True(machine.DeleteUninstallEntry());
        Assert.False(machine.UninstallEntryExists());
        Assert.Equal(Path.Combine(_profile, "Local"), machine.LocalApplicationData);
        Assert.Equal(Path.Combine(_profile, "Roaming"), machine.RoamingApplicationData);
        Assert.Equal(Path.Combine(_profile, "Local", "Programs", "AG1Sharp"), SetupLayout.For(machine).InstallDirectory);
    }

    [Fact]
    public void A_profiles_key_name_is_stable_and_ignores_case_and_a_trailing_separator() =>
        Assert.Equal(WindowsSetupMachine.ProfileName(@"C:\Temp\Profile"), WindowsSetupMachine.ProfileName(@"c:\temp\profile\"));

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        using (RegistryKey? profiles = Registry.CurrentUser.OpenSubKey(WindowsSetupMachine.ProfilesKey))
        {
            if (profiles is { SubKeyCount: 0, ValueCount: 0 })
            {
                Registry.CurrentUser.DeleteSubKey(WindowsSetupMachine.ProfilesKey, throwOnMissingSubKey: false);
            }
        }

        if (Directory.Exists(_profile))
        {
            Directory.Delete(_profile, recursive: true);
        }
    }

    private static (string? Path, bool Entry) UsersOwn()
    {
        using RegistryKey? environment = Registry.CurrentUser.OpenSubKey("Environment");
        using RegistryKey? entry = Registry.CurrentUser.OpenSubKey(SetupLayout.UninstallKey);
        return (environment?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string, entry is not null);
    }
}
