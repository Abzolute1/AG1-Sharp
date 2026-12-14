namespace Ag1.Cli.Setup;

/// <summary>Where an installation of AG1 Sharp lives for one user (P8.4 contract 5; plan revision 123, H2).</summary>
internal sealed record SetupLayout(string InstallDirectory, string ShortcutPath, string DataDirectory)
{
    /// <summary>The uninstall entry under the current user's hive.</summary>
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AG1Sharp";

    /// <summary>The name shown in Windows' list of apps, the Start menu and the uninstall entry.</summary>
    public const string DisplayName = "AG1 Sharp";

    /// <summary>The payload's manifest, beside the executables.</summary>
    public const string ManifestFile = "manifest.json";

    /// <summary>The oldest Windows build the product runs on (§4.2: Windows 11 23H2).</summary>
    public const int MinimumOsBuild = 22631;

    /// <summary>
    /// Where an install puts the new version together before it swaps it in: beside the installation, on the same volume, under a name
    /// no other program would choose. Only setup makes it, and only setup deletes it.
    /// </summary>
    public string StagingDirectory => InstallDirectory + ".setup-staging.ag1s";

    /// <summary>Where the earlier version is moved aside during the swap, until the new one is in place; then setup deletes it.</summary>
    public string OldDirectory => InstallDirectory + ".setup-old.ag1s";

    /// <summary>The layout for <paramref name="machine"/>'s user.</summary>
    public static SetupLayout For(ISetupMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return new SetupLayout(
            Path.Combine(machine.LocalApplicationData, "Programs", "AG1Sharp"),
            Path.Combine(machine.RoamingApplicationData, "Microsoft", "Windows", "Start Menu", "Programs", DisplayName + ".lnk"),
            Path.Combine(machine.LocalApplicationData, Contracts.Ipc.HostEnvironment.DefaultDirectoryName));
    }
}
