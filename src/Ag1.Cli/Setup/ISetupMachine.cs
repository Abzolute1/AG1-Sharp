namespace Ag1.Cli.Setup;

/// <summary>
/// What <c>ag1s setup</c> changes outside its own files (P8.4 contract 5; plan revision 123, design notes
/// H2): the user's <c>PATH</c>, the uninstall entry, the processes it runs, and the running executable's own deletion. The
/// Windows implementation writes the current user's registry; the tests' fake keeps it in memory.
/// </summary>
internal interface ISetupMachine
{
    /// <summary>
    /// Whether this is the install test's isolated profile (plan revision 130, H9), which has no registrations with Windows of its
    /// own: uninstall then leaves the user's notification registrations alone.
    /// </summary>
    bool Isolated { get; }

    /// <summary>Gives <paramref name="directory"/> the toolchain capability's read-and-execute entry (S-P3-32; plan revision 130, H9).</summary>
    void AllowContained(string directory);

    /// <summary>Windows' build number.</summary>
    int OsBuild { get; }

    /// <summary>The user's local application data directory (<c>%LOCALAPPDATA%</c>).</summary>
    string LocalApplicationData { get; }

    /// <summary>The user's roaming application data directory (<c>%APPDATA%</c>), under which the Start menu is.</summary>
    string RoamingApplicationData { get; }

    /// <summary>The directory the running <c>ag1s.exe</c> is in: an extracted release, or the installation.</summary>
    string PayloadDirectory { get; }

    /// <summary>The path of the running executable.</summary>
    string ProcessPath { get; }

    /// <summary>The user's own <c>PATH</c> (<c>HKCU\Environment</c>), or null when it has none.</summary>
    string? ReadUserPath();

    /// <summary>Writes the user's own <c>PATH</c> and tells the shell that the environment changed.</summary>
    void WriteUserPath(string value);

    /// <summary>Whether the uninstall entry <see cref="SetupLayout.UninstallKey"/> exists.</summary>
    bool UninstallEntryExists();

    /// <summary>Writes the uninstall entry's string and number values, replacing any entry there was.</summary>
    void WriteUninstallEntry(IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, int> numbers);

    /// <summary>Deletes the uninstall entry; false when there was none.</summary>
    bool DeleteUninstallEntry();

    /// <summary>
    /// The programs running from <paramref name="directory"/> or below, one line each (<c>ag1s-host.exe (process 1234)</c>); empty when
    /// none is. An install refuses to start while any is.
    /// </summary>
    IReadOnlyList<string> RunningFrom(string directory);

    /// <summary>Runs <paramref name="executable"/> to its end with no window and answers its exit code.</summary>
    Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes <paramref name="path"/>, the running executable, and then <paramref name="directory"/> if it is empty, once this
    /// process has ended (a running image cannot delete itself).
    /// </summary>
    void DeleteWhenExited(string path, string directory);
}
