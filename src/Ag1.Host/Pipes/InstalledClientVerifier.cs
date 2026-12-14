using Ag1.Contracts.Ipc;
using Ag1.Security.Windows.Ipc;
using Ag1.Security.Windows.Paths;

namespace Ag1.Host.Pipes;

/// <summary>
/// Gives the owner role only to AG1 Sharp's own installed clients in the Host's own Windows session (design spec §7.5,
/// revision 19, S-P3-43 and B-P3-03): <c>ag1s.exe</c> at a console with a window, and <c>ag1s-desktop.exe</c> with a window
/// a person can see (plan revision 82, C27). A Host started with AG1-dev's headless-owner switch, and serving a data directory other
/// than the user's own default one (<see cref="HostOptions.DevHeadlessOwner"/>), also admits those clients without such a window, so
/// the supervised runner's unseen Preview pane can answer its local runs. The Host holds each installed client open from its start, so it cannot be
/// replaced while the Host runs, and recognises a client's image by volume serial and file id. Whether the client's console
/// has a window, a helper finds out: the Host itself, started detached as <c>ag1s-host --console-check &lt;pid&gt;</c>; the
/// desktop's window the Host looks at itself. Offline changes none of this.
/// </summary>
internal sealed class InstalledClientVerifier : IClientVerifier, IDisposable
{
    /// <summary>The Host's own option that runs the console helper.</summary>
    public const string ConsoleCheckOption = "--console-check";

    /// <summary>How long the Host waits for the console helper's answer.</summary>
    private static readonly TimeSpan ConsoleCheckLimit = TimeSpan.FromSeconds(2);

    private readonly HeldFile? _installed;
    private readonly HeldFile? _desktop;
    private readonly string _helper;
    private readonly string _helperArguments;
    private readonly int _hostSession;
    private readonly bool _allowHeadlessOwner;

    /// <summary>Creates the verifier of an installation.</summary>
    /// <param name="installDirectory">The directory the Host was started from, with the installed client.</param>
    /// <param name="helper">The executable that answers <paramref name="helperArguments"/> and a process id: the Host's own.</param>
    /// <param name="helperArguments">What the helper is given before the process id; <see cref="ConsoleCheckOption"/> for the Host.</param>
    /// <param name="allowHeadlessOwner">Whether a verified held client is admitted without its usual visible window; see <see cref="For"/>.</param>
    public InstalledClientVerifier(string installDirectory, string helper, string helperArguments = ConsoleCheckOption, bool allowHeadlessOwner = false)
    {
        _installed = HeldFile.Open(Path.Combine(installDirectory, HostEnvironment.CliExecutable));
        _desktop = HeldFile.Open(Path.Combine(installDirectory, HostEnvironment.DesktopExecutable));
        _helper = helper;
        _helperArguments = helperArguments;
        _hostSession = UserPipe.CurrentSessionId();
        _allowHeadlessOwner = allowHeadlessOwner;
    }

    /// <summary>
    /// The verifier of the installation <paramref name="options"/> names, admitting clients without a window only as
    /// <see cref="HostOptions.DevHeadlessOwner"/> says: never for the user's own default data directory.
    /// </summary>
    public static InstalledClientVerifier For(HostOptions options, string helper, string helperArguments = ConsoleCheckOption)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new InstalledClientVerifier(options.InstallDirectory, helper, helperArguments, options.DevHeadlessOwner);
    }

    /// <summary>Whether the installed client was found and is held; when it is not, nobody is an owner.</summary>
    public bool HoldsInstalledClient => _installed is not null;

    /// <summary>Whether the installed desktop was found and is held (C27); when it is not, no desktop is an owner.</summary>
    public bool HoldsDesktop => _desktop is not null;

    public RoleDecision Decide(string requestedRole, ConnectedClient? client) => OwnerRule.Decide(
        requestedRole,
        new OwnerRule.Evidence(
            Identified: client is not null,
            InstalledClient: () => client!.ImagePath is not { } image
                ? OwnerRule.Client.Neither
                : _installed is not null && _installed.IsSameFile(image) ? OwnerRule.Client.Cli
                : _desktop is not null && _desktop.IsSameFile(image) ? OwnerRule.Client.Desktop
                : OwnerRule.Client.Neither,
            ClientSession: client?.SessionId ?? 0,
            HostSession: _hostSession,
            IsTheConnectedProcess: () => client!.CreatedBeforeConnection && client.StillRuns,
            HasConsoleWindow: () => _allowHeadlessOwner || ConsoleWindowCheck.InHelper(_helper, _helperArguments, client!.ProcessId, ConsoleCheckLimit),
            HasSeenWindow: () => _allowHeadlessOwner || DesktopWindowCheck.HasSeenWindow(client!.ProcessId)));

    public void Dispose()
    {
        _installed?.Dispose();
        _desktop?.Dispose();
    }
}
