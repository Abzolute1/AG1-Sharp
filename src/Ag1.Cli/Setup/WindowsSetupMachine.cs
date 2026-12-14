using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Cli.Setup;

/// <summary>
/// The current user's machine for <c>ag1s setup</c> (plan revision 123, H2): <c>HKCU\Environment</c>'s <c>Path</c>, kept as the
/// kind of value it was (an expandable string stays one) and announced with <c>WM_SETTINGCHANGE</c>; the uninstall entry under
/// <c>HKCU</c>; processes run with no window; and the running executable deleted, once it has ended, by a <c>cmd.exe</c> that
/// outlives it. Nothing here needs elevation.
/// <para>
/// Offline, <c>AG1S_SETUP_PROFILE=&lt;dir&gt;</c> makes it an isolated profile for the install test (plan revision 130, H9): the two
/// application data folders are <c>&lt;dir&gt;\Local</c> and <c>&lt;dir&gt;\Roaming</c>, and every key it writes is under
/// <c>HKCU\Software\AG1Sharp-SetupProfiles\&lt;16 hex of the folder's hash&gt;</c> instead of the user's own, and nothing is
/// announced. The user's own <c>PATH</c>, uninstall entries and folders are never read or written then.
/// </para>
/// </summary>
internal sealed class WindowsSetupMachine : ISetupMachine
{
    /// <summary>The variable that names an isolated profile's folder; read only offline.</summary>
    public const string ProfileVariable = "AG1S_SETUP_PROFILE";

    /// <summary>The key under the current user's hive that holds every isolated profile's keys.</summary>
    public const string ProfilesKey = @"Software\AG1Sharp-SetupProfiles";

    private const string EnvironmentKey = "Environment";
    private const string PathValue = "Path";
    private readonly string? _profile;
    private readonly string _keys;

    /// <summary>The user's own machine.</summary>
    public WindowsSetupMachine()
        : this(profile: null)
    {
    }

    private WindowsSetupMachine(string? profile)
    {
        _profile = profile;
        _keys = profile is null ? string.Empty : ProfilesKey + "\\" + ProfileName(profile) + "\\";
    }

    /// <summary>Whether this is an isolated profile, which has no registrations with Windows of its own.</summary>
    public bool Isolated => _profile is not null;

    public int OsBuild => Environment.OSVersion.Version.Build;

    public void AllowContained(string directory) => ContainedAccess.Allow(directory);

    public string LocalApplicationData => _profile is null ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : Path.Combine(_profile, "Local");

    public string RoamingApplicationData => _profile is null ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Path.Combine(_profile, "Roaming");

    /// <summary>
    /// The machine of this process: an isolated profile when <see cref="ProfileVariable"/> names a full path and the client is
    /// offline, the user's own when it is not set; null, with the reason, when it is set but cannot be used.
    /// </summary>
    public static WindowsSetupMachine? ForProcess(bool offline, out string? refused)
    {
        refused = null;
        string? profile = Environment.GetEnvironmentVariable(ProfileVariable);
        if (string.IsNullOrEmpty(profile))
        {
            return new WindowsSetupMachine();
        }

        if (!offline || !Path.IsPathFullyQualified(profile))
        {
            refused = $"{ProfileVariable} is for the install test: it needs AG1S_OFFLINE=1 and a full path.";
            return null;
        }

        return ForProfile(profile);
    }

    /// <summary>The isolated profile in <paramref name="profile"/>, a full path.</summary>
    public static WindowsSetupMachine ForProfile(string profile) => new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile)));

    /// <summary>The name of an isolated profile's key: 16 hex characters of the SHA-256 of its folder, in lower case.</summary>
    public static string ProfileName(string profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile)).ToUpperInvariant())))[..16];
    }

    public string PayloadDirectory => AppContext.BaseDirectory;

    public string ProcessPath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, Contracts.Ipc.HostEnvironment.CliExecutable);

    public string? ReadUserPath()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_keys + EnvironmentKey);
        return key?.GetValue(PathValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public void WriteUserPath(string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(_keys + EnvironmentKey);
        RegistryValueKind kind = key.GetValueNames().Contains(PathValue, StringComparer.OrdinalIgnoreCase) ? key.GetValueKind(PathValue) : RegistryValueKind.ExpandString;
        key.SetValue(PathValue, value, kind is RegistryValueKind.String or RegistryValueKind.ExpandString ? kind : RegistryValueKind.ExpandString);
        if (_profile is null)
        {
            Announce();
        }
    }

    public bool UninstallEntryExists()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_keys + SetupLayout.UninstallKey);
        return key is not null;
    }

    public void WriteUninstallEntry(IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, int> numbers)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(numbers);
        Registry.CurrentUser.DeleteSubKeyTree(_keys + SetupLayout.UninstallKey, throwOnMissingSubKey: false);
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(_keys + SetupLayout.UninstallKey);
        foreach ((string name, string value) in strings)
        {
            key.SetValue(name, value, RegistryValueKind.String);
        }

        foreach ((string name, int value) in numbers)
        {
            key.SetValue(name, value, RegistryValueKind.DWord);
        }
    }

    public bool DeleteUninstallEntry()
    {
        bool existed = UninstallEntryExists();
        Registry.CurrentUser.DeleteSubKeyTree(_keys + SetupLayout.UninstallKey, throwOnMissingSubKey: false);
        return existed;
    }

    /// <summary>
    /// Each process whose image is under <paramref name="directory"/>, read with the least access Windows offers
    /// (<c>PROCESS_QUERY_LIMITED_INFORMATION</c>); a process that cannot be opened at all (another user's, or a protected one) cannot be
    /// running from this user's installation, which only this user can write.
    /// </summary>
    public IReadOnlyList<string> RunningFrom(string directory)
    {
        string under = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        var running = new List<string>();
        foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcesses())
        {
            using (process)
            {
                if (ImageOf(process.Id) is { } image && image.StartsWith(under, StringComparison.OrdinalIgnoreCase))
                {
                    running.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Path.GetFileName(image)} (process {process.Id})"));
                }
            }
        }

        return running;
    }

    private static string? ImageOf(int processId)
    {
        using Microsoft.Win32.SafeHandles.SafeFileHandle handle = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (handle.IsInvalid)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[1024];
        uint length = (uint)buffer.Length;
        return PInvoke.QueryFullProcessImageName(handle, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref length) ? new string(buffer[..(int)length]) : null;
    }

    public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        string commandLine = string.Join(' ', [Quote(executable), .. arguments.Select(Quote)]);
        return Task.Run(() => Start(executable, commandLine, PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW, wait: true) ?? -1, cancellationToken);
    }

    public void DeleteWhenExited(string path, string directory)
    {
        // The command waits about two seconds (three echo requests to loopback), then deletes the file and the emptied folder.
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        _ = Start(cmd, $"{Quote(cmd)} /d /c ping 127.0.0.1 -n 3 >nul & del /f /q {Quote(path)} & rmdir {Quote(directory)}", PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW | PROCESS_CREATION_FLAGS.DETACHED_PROCESS, wait: false);
    }

    private static string Quote(string argument) => argument.Length > 0 && !argument.Any(static c => c is ' ' or '\t' or '"') ? argument : "\"" + argument + "\"";

    /// <summary>
    /// Starts <paramref name="executable"/> as the Host's launcher does (no handle inherited, its own folder as the working
    /// directory); with <paramref name="wait"/>, waits for it and answers its exit code. Null when it did not start.
    /// </summary>
    private static unsafe int? Start(string executable, string commandLine, PROCESS_CREATION_FLAGS flags, bool wait)
    {
        Span<char> line = stackalloc char[commandLine.Length + 1];
        commandLine.CopyTo(line);
        line[commandLine.Length] = '\0';
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        if (!PInvoke.CreateProcess(executable, ref line, null, null, bInheritHandles: false, flags | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT, null, Path.GetDirectoryName(executable), in startup, out PROCESS_INFORMATION process))
        {
            return null;
        }

        try
        {
            if (!wait)
            {
                return 0;
            }

            _ = PInvoke.WaitForSingleObject(process.hProcess, PInvoke.INFINITE);
            uint code;
            return PInvoke.GetExitCodeProcess(process.hProcess, &code) ? unchecked((int)code) : -1;
        }
        finally
        {
            PInvoke.CloseHandle(process.hThread);
            PInvoke.CloseHandle(process.hProcess);
        }
    }

    /// <summary>Tells running programs that the user's environment changed, as the System control panel does.</summary>
    private static unsafe void Announce()
    {
        fixed (char* environment = "Environment")
        {
            _ = PInvoke.SendMessageTimeout(
                HWND.HWND_BROADCAST,
                PInvoke.WM_SETTINGCHANGE,
                default,
                (nint)environment,
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG,
                5_000,
                out _);
        }
    }
}
