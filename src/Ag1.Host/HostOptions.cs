using Ag1.Contracts.Ipc;
using Ag1.Hosting;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Host;

/// <summary>Where a Host keeps its data, what its pipe is called and where its executables are.</summary>
/// <param name="DataDirectory">The data root: journal, blobs, session scratch directories, the boundary key.</param>
/// <param name="PipeName">The name of the UI pipe, without the <c>\\.\pipe\</c> prefix.</param>
/// <param name="InstallDirectory">The directory of the installed executables.</param>
/// <param name="ContainedDirectory">The directory of the executables that run inside containers; the one directory containers may read.</param>
/// <param name="Offline">Whether models are transcripts; it changes nothing else, and never who is an owner (revision 19).</param>
/// <param name="BuildId">The build, as told to clients and recorded with the journal epoch.</param>
/// <param name="RecordDirectory">
/// The full path of the directory every session's model is recorded in, from <c>AG1S_RECORD</c>; null for no recording
/// (P5.4 contract 11; plan revision 66, C3).
/// </param>
/// <param name="Provider">
/// The built-in provider profile <c>AG1S_PROVIDER</c> names, as given; null when it is unset or blank (plan revision 68, C1).
/// </param>
internal sealed record HostOptions(string DataDirectory, string PipeName, string InstallDirectory, string ContainedDirectory, bool Offline, string BuildId, string? RecordDirectory = null, string? Provider = null)
{
    /// <summary>The journal's directory.</summary>
    public string JournalDirectory => Path.Combine(DataDirectory, "journal");

    /// <summary>The file that holds the key the envelope boundaries are derived from.</summary>
    public string BoundaryKeyPath => Path.Combine(DataDirectory, "boundary.key");

    /// <summary>
    /// Which containers a grant runs in (2026-12-03): named by the granted folder and the data root for the installed Host; a
    /// test's Host leases them from the tests' fixed pool, so that a test run starts no container that was never started before.
    /// </summary>
    public Domain.Containment.IContainerNames Containers { get; init; } = new Domain.Containment.FolderContainers(DataDirectory);

    /// <summary>
    /// The highest folder that gets a traverse entry above what containers are given (audit 2026-12-02, W): none for the user's
    /// Host, which opens every folder of the user's above its grants; a test's Host stays inside its own folder, so that it
    /// never adds or removes an entry on the user's folders that the user's own Host, or another test's, relies on (seen
    /// 2026-12-03: test Hosts changing <c>AppData\Local</c> at once, and a revoke taking away an entry it had not added).
    /// </summary>
    public string? TraverseFloor { get; init; }

    /// <summary>
    /// The folder a chat with no folder of its own works in (2026-12-03): <c>%USERPROFILE%\AG1 Sharp</c> for the user's Host, the
    /// folder the desktop has used since plan revision 135; beside the data root for a Host given one of its own.
    /// </summary>
    public string HomeDirectory { get; init; } = DataDirectory.TrimEnd('\\', '/') + "-home";

    /// <summary>
    /// Whether an installed client is an owner without a console window or a seen desktop window: <c>AG1S_DEV_HEADLESS_OWNER=1</c>,
    /// for AG1-dev's supervised runner, honoured only when <see cref="DataDirectory"/> is not the user's own default one.
    /// </summary>
    public bool DevHeadlessOwner { get; init; }

    /// <summary>
    /// Whether host-control questions are granted without asking, unless Windows Hello is required: <c>AG1S_DEV_HEADLESS_AUTO_APPROVE=1</c>,
    /// for AG1-dev's supervised runner, honoured only when <see cref="DataDirectory"/> is not the user's own default one.
    /// </summary>
    public bool DevAutoApprove { get; init; }

    /// <summary>
    /// The owner's profile folder, below which are the owner's own skill folders, <c>.claude\skills</c> and <c>.agents\skills</c> (skills,
    /// slice 6): the user's profile for a Host the environment starts, null for a test's Host, which never looks at the owner's folders.
    /// Whatever it is, those folders are listed only once the owner turns them on.
    /// </summary>
    public string? SkillsProfile { get; init; }

    /// <summary>
    /// The installation's folder of the skills AG1 ships (skills of 2026-12-10), <c>skills</c> beside the executables, whose files its
    /// <c>manifest.json</c> names; null for a test's Host unless the test gives one.
    /// </summary>
    public string? BundledSkills { get; init; }

    /// <summary>The AG1-dev variables that are set to <c>1</c> and not honoured, as the Host's log names them; null for none.</summary>
    public string? DevIgnored { get; init; }

    /// <summary>The tool host.</summary>
    public string ToolHostPath => Path.Combine(ContainedDirectory, "ag1s-toolhost.exe");

    /// <summary>The probe that verifies a new workspace grant from inside a container.</summary>
    public string ProbePath => Path.Combine(ContainedDirectory, "ag1s-probe.exe");

    /// <summary>The options the environment of this process asks for.</summary>
    /// <remarks>
    /// The provider falls back to the user's saved environment (<c>HKCU\Environment</c>) when the process's own has none: a Host
    /// started by a program older than the setting did not inherit it, and had no model (plan revision 140). Offline, never.
    /// </remarks>
    public static HostOptions FromEnvironment() =>
        FromEnvironment(static name => Variable(name, Environment.GetEnvironmentVariable, static saved => Environment.GetEnvironmentVariable(saved, EnvironmentVariableTarget.User)));

    /// <summary>
    /// The variable <paramref name="name"/> from the process's environment; for the provider alone, when the process has none
    /// and is not offline, from the user's saved environment.
    /// </summary>
    internal static string? Variable(string name, Func<string, string?> process, Func<string, string?> user)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(user);
        if (process(name) is { Length: > 0 } value)
        {
            return value;
        }

        return string.Equals(name, HostEnvironment.ProviderVariable, StringComparison.Ordinal) && !HostEnvironment.IsOffline(process(HostEnvironment.OfflineVariable))
            ? user(name)
            : null;
    }

    /// <summary>The options an environment whose variables <paramref name="variable"/> reads asks for.</summary>
    public static HostOptions FromEnvironment(Func<string, string?> variable) =>
        FromEnvironment(variable, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// The options an environment whose variables <paramref name="variable"/> reads asks for, for a user whose local application data
    /// is <paramref name="localApplicationData"/>; a test names a folder of its own, never the user's.
    /// </summary>
    internal static HostOptions FromEnvironment(Func<string, string?> variable, string localApplicationData)
    {
        ArgumentNullException.ThrowIfNull(variable);
        (string data, string pipe) = HostEnvironment.Locate(UserPipe.CurrentUserSid(), localApplicationData, variable(HostEnvironment.DataDirectoryVariable));
        string build = typeof(HostOptions).Assembly.GetName().Version?.ToString() ?? "0";
        bool offline = HostEnvironment.IsOffline(variable(HostEnvironment.OfflineVariable));
        string? record = variable(HostEnvironment.RecordVariable) is { } named && !string.IsNullOrWhiteSpace(named) ? Path.GetFullPath(named) : null;
        string? provider = variable(HostEnvironment.ProviderVariable) is { } chosen && !string.IsNullOrWhiteSpace(chosen) ? chosen : null;
        string? own = variable(HostEnvironment.DataDirectoryVariable);

        // The AG1-dev switches act on the directory served, never on the owner's own: there they are as if unset.
        string? headless = variable(HostEnvironment.DevHeadlessOwnerVariable);
        string? approve = variable(HostEnvironment.DevAutoApproveVariable);
        bool devHeadless = DevSwitch.Honoured(headless, data, localApplicationData);
        bool devApprove = DevSwitch.Honoured(approve, data, localApplicationData);
        string[] ignored = [.. new[]
        {
            string.Equals(headless, "1", StringComparison.Ordinal) && !devHeadless ? HostEnvironment.DevHeadlessOwnerVariable : null,
            string.Equals(approve, "1", StringComparison.Ordinal) && !devApprove ? HostEnvironment.DevAutoApproveVariable : null,
        }.OfType<string>()];
        return new HostOptions(data, pipe, AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "contained"), offline, build, record, provider)
        {
            DevHeadlessOwner = devHeadless,
            DevAutoApprove = devApprove,
            DevIgnored = ignored.Length == 0 ? null : string.Join(" and ", ignored),
            SkillsProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            BundledSkills = Path.Combine(AppContext.BaseDirectory, "skills"),
            HomeDirectory = string.IsNullOrWhiteSpace(own)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AG1 Sharp")
                : Path.GetFullPath(data).TrimEnd('\\') + "-home",
        };
    }
}
