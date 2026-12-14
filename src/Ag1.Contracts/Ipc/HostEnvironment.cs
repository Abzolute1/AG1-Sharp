namespace Ag1.Contracts.Ipc;

/// <summary>
/// What the Host and its clients must agree on to find each other: where the Host keeps its data and the name
/// of its pipe (design spec §5.2, ADR-03).
/// </summary>
public static class HostEnvironment
{
    /// <summary>The environment variable that puts the Host's data somewhere other than the user's default place.</summary>
    public const string DataDirectoryVariable = "AG1S_DATA_DIR";

    /// <summary>The environment variable that, set to <c>1</c>, makes the Host and the CLI work offline from transcripts.</summary>
    public const string OfflineVariable = "AG1S_OFFLINE";

    /// <summary>
    /// The environment variable that names a directory in which the Host records every session's model as a transcript,
    /// redacted (P5.4 contract 11; plan revision 66, C3). Empty or unset, nothing is recorded.
    /// </summary>
    public const string RecordVariable = "AG1S_RECORD";

    /// <summary>
    /// The environment variable that names the built-in provider profile every session of the Host talks to, <c>local</c>
    /// or <c>anthropic</c> (plan revision 68, design notes C1). Empty or unset, none.
    /// </summary>
    public const string ProviderVariable = "AG1S_PROVIDER";

    /// <summary>
    /// The AG1-dev variable that, set to <c>1</c>, lets the supervised runner's clients be owners without a console or a seen
    /// window. It is honoured only for a data directory other than the user's own default one.
    /// </summary>
    public const string DevHeadlessOwnerVariable = "AG1S_DEV_HEADLESS_OWNER";

    /// <summary>
    /// The AG1-dev variable that, set to <c>1</c>, grants the Host's control questions without asking anyone, unless Windows Hello
    /// is required. It is honoured only for a data directory other than the user's own default one.
    /// </summary>
    public const string DevAutoApproveVariable = "AG1S_DEV_HEADLESS_AUTO_APPROVE";

    /// <summary>The directory under the user's local application data that holds the journal by default.</summary>
    public const string DefaultDirectoryName = "AG1Sharp";

    /// <summary>The file name of the Host.</summary>
    public const string HostExecutable = "ag1s-host.exe";

    /// <summary>The file name of the command-line client.</summary>
    public const string CliExecutable = "ag1s.exe";

    /// <summary>The file name of the desktop (plan revision 70; its owner rule, plan revision 82, C27).</summary>
    public const string DesktopExecutable = "ag1s-desktop.exe";

    /// <summary>The folder under the data directory that holds the Host's log (audit 2026-12-02, P4).</summary>
    public const string LogDirectoryName = "logs";

    /// <summary>The Host's current log file; older ones are <c>host.1.log</c>, <c>host.2.log</c> and so on.</summary>
    public const string LogFileName = "host.log";

    /// <summary>The file a Host that failed to start leaves behind, for the client that started it to show (P4).</summary>
    public const string StartErrorFileName = "last-start-error.txt";

    /// <summary>The folder of the Host's log for the data directory <paramref name="dataDirectory"/>.</summary>
    public static string LogDirectory(string dataDirectory) => Path.Combine(dataDirectory, LogDirectoryName);

    /// <summary>Whether a value of <see cref="OfflineVariable"/> turns offline mode on.</summary>
    public static bool IsOffline(string? value) => string.Equals(value, "1", StringComparison.Ordinal);

    /// <summary>The user's own default data directory, in <paramref name="localApplicationData"/>.</summary>
    public static string DefaultDirectory(string localApplicationData) => Path.Combine(localApplicationData, DefaultDirectoryName);

    /// <summary>The data directory a Host serves: the full path of <paramref name="dataDirectory"/>, or the default when it is blank.</summary>
    /// <param name="localApplicationData">The user's local application data directory.</param>
    /// <param name="dataDirectory">The value of <see cref="DataDirectoryVariable"/>, if any.</param>
    public static string DataDirectory(string localApplicationData, string? dataDirectory) =>
        string.IsNullOrWhiteSpace(dataDirectory) ? DefaultDirectory(localApplicationData) : Path.GetFullPath(dataDirectory);

    /// <summary>The data directory and the pipe name of the Host that serves it.</summary>
    /// <param name="userSid">The current user's security identifier.</param>
    /// <param name="localApplicationData">The user's local application data directory.</param>
    /// <param name="dataDirectory">The value of <see cref="DataDirectoryVariable"/>, if any.</param>
    public static (string DataDirectory, string PipeName) Locate(string userSid, string localApplicationData, string? dataDirectory)
    {
        string full = DataDirectory(localApplicationData, dataDirectory);
        return (full, string.IsNullOrWhiteSpace(dataDirectory) ? IpcProtocol.PipeName(userSid) : IpcProtocol.PipeName(userSid, full));
    }
}
