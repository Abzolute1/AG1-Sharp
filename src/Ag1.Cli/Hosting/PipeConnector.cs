using System.Security.Principal;
using Ag1.Contracts.Ipc;
using Ag1.Hosting;

namespace Ag1.Cli.Hosting;

/// <summary>
/// Connects to the current user's Host on its pipe (design spec ADR-03) and, when asked to, starts the Host
/// first if nothing serves the pipe. The pipe is used only when the Host installed beside this client serves it
/// (audit 2026-12-02, P2).
/// </summary>
internal sealed class PipeConnector : IHostConnector
{
    private readonly HostPipeClient _pipe;
    private readonly TimeProvider _time;

    /// <summary>Creates a connector for one pipe and the Host executable that must serve it, and is started when none does.</summary>
    /// <param name="pipeName">The pipe's name.</param>
    /// <param name="hostExecutable">The full path of the Host.</param>
    /// <param name="dataDirectory">The Host's data directory, where it writes its log; the executable's own directory when null.</param>
    /// <param name="time">The clock of the wait for a started Host.</param>
    public PipeConnector(string pipeName, string hostExecutable, string? dataDirectory = null, TimeProvider? time = null)
    {
        _pipe = new HostPipeClient(pipeName, hostExecutable, dataDirectory ?? Path.GetDirectoryName(hostExecutable) ?? hostExecutable);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The folder of the Host's log (audit 2026-12-02, P4).</summary>
    public string LogDirectory => _pipe.LogDirectory;

    /// <summary>The connector for the current user's Host: its pipe, and the executable installed beside this client.</summary>
    public static PipeConnector ForCurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        (string data, string pipeName) = HostEnvironment.Locate(
            identity.User?.Value ?? string.Empty,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetEnvironmentVariable(HostEnvironment.DataDirectoryVariable));
        return new PipeConnector(pipeName, Path.Combine(AppContext.BaseDirectory, HostEnvironment.HostExecutable), data);
    }

    public Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken) =>
        _pipe.ConnectAsync(start ? () => HostLauncher.Start(_pipe.HostExecutable) : null, _time, cancellationToken);
}
