using System.Security.Principal;
using Ag1.Contracts.Ipc;
using Ag1.Hosting;

namespace Ag1.Desktop.Presentation.Hosting;

/// <summary>
/// The current user's Host on its pipe (design spec ADR-03), found exactly as the CLI finds it, with
/// <c>AG1S_DATA_DIR</c> honoured (plan revision 70, C3). The pipe is used only when the Host installed beside the desktop
/// serves it (audit 2026-12-02, P2); a Host that does not come up says why (P4).
/// </summary>
public sealed class PipeHostConnector : IHostConnector
{
    private readonly HostPipeClient _pipe;
    private readonly IHostLauncher? _launcher;
    private readonly TimeProvider _time;

    /// <summary>A connector for one pipe, served by <paramref name="hostExecutable"/>; with no launcher it never starts a Host.</summary>
    /// <param name="pipeName">The pipe's name.</param>
    /// <param name="hostExecutable">The full path of the Host that must serve the pipe.</param>
    /// <param name="dataDirectory">The Host's data directory, where it writes its log.</param>
    /// <param name="launcher">Starts the Host; null never to.</param>
    /// <param name="time">The clock of the wait for a started Host; the system's when null.</param>
    public PipeHostConnector(string pipeName, string hostExecutable, string dataDirectory, IHostLauncher? launcher, TimeProvider? time = null)
    {
        _pipe = new HostPipeClient(pipeName, hostExecutable, dataDirectory);
        _launcher = launcher;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The folder of the Host's log (audit 2026-12-02, P4).</summary>
    public string LogDirectory => _pipe.LogDirectory;

    /// <summary>
    /// The connector of the current user's Host, as <see cref="HostEnvironment.Locate"/> names its pipe and data directory: the Host
    /// installed beside this app must serve it.
    /// </summary>
    public static PipeHostConnector ForCurrentUser(string? dataDirectory, IHostLauncher? launcher)
    {
        using var identity = WindowsIdentity.GetCurrent();
        (string data, string pipe) = HostEnvironment.Locate(
            identity.User?.Value ?? string.Empty,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            dataDirectory);
        return new PipeHostConnector(pipe, Path.Combine(AppContext.BaseDirectory, HostEnvironment.HostExecutable), data, launcher);
    }

    /// <summary>The pipe of the current user's Host, as <see cref="HostEnvironment.Locate"/> names it.</summary>
    public static string CurrentUserPipe(string? dataDirectory)
    {
        using var identity = WindowsIdentity.GetCurrent();
        return HostEnvironment.Locate(
            identity.User?.Value ?? string.Empty,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            dataDirectory).PipeName;
    }

    /// <inheritdoc />
    /// <exception cref="HostIdentityException">The pipe is served by another account or another program; nothing was sent.</exception>
    /// <exception cref="HostStartException">The Host was to be started and did not come up; the message says why.</exception>
    public Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken) =>
        _pipe.ConnectAsync(start && _launcher is { } launcher ? launcher.Start : null, _time, cancellationToken);
}
