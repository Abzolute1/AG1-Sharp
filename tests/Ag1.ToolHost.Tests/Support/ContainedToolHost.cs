using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>The native <c>ag1s-toolhost</c> running inside a tier, with a <see cref="HostEnd"/> on its pipes.</summary>
internal sealed class ContainedToolHost : IAsyncDisposable
{
    private readonly IContainedProcess _process;

    private ContainedToolHost(IContainedProcess process, HostEnd host)
    {
        _process = process;
        Host = host;
    }

    /// <summary>Where the test build puts the native tool host: beside the probe, in the folder containers may read.</summary>
    public static string ExecutablePath => Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe");

    /// <summary>The Host's end of the channel.</summary>
    public HostEnd Host { get; }

    /// <summary>How the process ends.</summary>
    public Task<ContainedExit> Completion => _process.Completion;

    /// <summary>The contained tool host's process id (plan revision 122, H1: its working set is a §10.6 budget).</summary>
    public int Pid => _process.Receipt.Pid;

    /// <summary>Launches the tool host in <paramref name="tier"/> for a granted workspace and completes the handshake.</summary>
    public static Task<ContainedToolHost> StartAsync(ContainmentFixture fixture, WorkspaceGrant grant, ContainmentTier tier) =>
        StartAsync(fixture, grant, tier, ToolBench.Interpreters);

    /// <summary>Launches the tool host with <paramref name="interpreters"/> pinned, as the Host pins a session's, and completes the handshake.</summary>
    public static async Task<ContainedToolHost> StartAsync(
        ContainmentFixture fixture, WorkspaceGrant grant, ContainmentTier tier, IReadOnlyList<Ag1.Domain.Tools.InterpreterIdentity> interpreters, ContainerRole role = ContainerRole.Tier)
    {
        ContainedToolHost toolHost = await LaunchAsync(fixture, grant, tier, ToolHostConfig.For(grant, tier, contained: true, interpreters), role);
        toolHost.Host.Interpreters = interpreters;
        try
        {
            await toolHost.Host.HandshakeAsync();
            return toolHost;
        }
        catch (InvalidOperationException failure)
        {
            try
            {
                ContainedExit ended = await toolHost.Completion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                using var reader = new StreamReader(toolHost._process.StandardError, leaveOpen: true);
                string message = await reader.ReadToEndAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                string[] clues = ["access", "denied", "permission", "granted", "workspace", "failed", "program", "path", "Windows", "open", "Console", "Error", "config", "file", "System.", "Exception", "AppContainer", "directory", "workspace handle"];
                string indicators = string.Join(' ', clues.Where(item => message.Contains(item, StringComparison.OrdinalIgnoreCase)));
                string detail = message.Trim();
                const string prefix = "GetFinalPathNameByHandle failed with error ";
                if (detail.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(detail[prefix.Length..].TrimEnd('.'), out int code))
                {
                    indicators += $" GetFinalPathNameByHandle={code}";
                }
                throw new InvalidOperationException($"Test helper startup exit=0x{ended.ExitCode:X8}, timeout={ended.TimedOut}, stderr length={message.Length}, indicators={indicators}", failure);
            }
            finally
            {
                await toolHost.DisposeAsync();
            }
        }
        catch
        {
            await toolHost.DisposeAsync();
            throw;
        }
    }

    /// <summary>Launches the tool host with a configuration of the test's own making, without a handshake.</summary>
    public static async Task<ContainedToolHost> LaunchAsync(ContainmentFixture fixture, WorkspaceGrant grant, ContainmentTier tier, ToolHostConfig config, ContainerRole role = ContainerRole.Tier)
    {
        Assert.True(File.Exists(ExecutablePath), $"The tool host was not published to '{ExecutablePath}'; build the test project.");
        LaunchRequest request = ContainmentFixture.Request(grant, tier, fixture.NewSession(), ExecutablePath, ToolHostConfig.Option, config.ToArgument()) with { Role = role };
        IContainedProcess process = await fixture.Launcher.LaunchAsync(request, TestContext.Current.CancellationToken);
        return new ContainedToolHost(process, new HostEnd(process.StandardInput, process.StandardOutput));
    }

    public ValueTask DisposeAsync() => _process.DisposeAsync();
}
