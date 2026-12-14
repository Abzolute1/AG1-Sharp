using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Mcp.Client;
using Ag1.Mcp.Transport;

namespace Ag1.Host.Mcp;

/// <summary>
/// One stdio MCP server, launched contained (P7.4 contract 2; plan revision 107, design notes C6; audit 2026-12-02
/// T3, T10): the client over its pipes, its stderr pumped into a ring the owner can read, and the launch's receipt for the identity
/// check of step 4. Its tier's job bounds it like any command; the launch's wall-clock limit is its longest life, at most a day.
/// Disposing it ends the server's whole process tree, so nothing of it outlives its use.
/// </summary>
internal sealed class McpStdioServer : McpConnection
{
    /// <summary>What the launch's wall-clock limit allows the server to start in, on top of the operation's time limit.</summary>
    public static readonly TimeSpan StartAllowance = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan PumpBound = TimeSpan.FromSeconds(5);

    private readonly IContainedProcess _process;
    private readonly Task _pump;
    private int _disposed;

    private McpStdioServer(IContainedProcess process, TimeProvider time, string version)
    {
        _process = process;
        Client = new McpClient(new McpStdioTransport(process.StandardInput, process.StandardOutput), time, version, Ag1.Mcp.Wire.McpProtocol.StdioRevisions);
        _pump = Stderr.PumpAsync(process.StandardError, CancellationToken.None);
    }

    private Ag1.Mcp.Wire.McpServerInfo? _info;

    /// <summary>The client over the server's pipes.</summary>
    public override McpClient Client { get; }

    /// <inheritdoc/>
    public override Ag1.Mcp.Wire.McpServerInfo? Info => _info;

    /// <inheritdoc/>
    public override int? Pid => Receipt.Pid;

    /// <inheritdoc/>
    public override bool IsSound => Volatile.Read(ref _disposed) == 0 && !Client.IsBroken && IsRunning;

    /// <summary>The last bytes the server wrote on stderr.</summary>
    public McpStderrTail Stderr { get; } = new(McpStderrTail.OwnerCapacity);

    /// <summary>How the server was started, its executable's SHA-256 among it.</summary>
    public LaunchReceipt Receipt => _process.Receipt;

    /// <summary>How the server's process tree ended.</summary>
    public Task<ContainedExit> Completion => _process.Completion;

    /// <summary>Launches the server described by <paramref name="launch"/> through <paramref name="launcher"/>.</summary>
    /// <exception cref="Ag1.Domain.Errors.ContainmentException">The launch was refused or could not be proven.</exception>
    public static async Task<McpStdioServer> StartAsync(IContainmentLauncher launcher, McpStdioLaunch launch, TimeProvider time, string version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(time);
        int limitMs = (int)Math.Min(Math.Ceiling((launch.OperationLimit + StartAllowance).TotalMilliseconds), LaunchRequest.MaxTimeoutMs);
        var request = new LaunchRequest(launch.Tier, launch.WorkspaceId, launch.SessionId, launch.Executable, launch.Arguments, limitMs, Variables: launch.Variables);
        IContainedProcess process = await launcher.LaunchAsync(request, cancellationToken).ConfigureAwait(false);
        return new McpStdioServer(process, time, version);
    }

    /// <summary>
    /// The handshake, within the start's allowance rather than a call's 15 s: a contained server just launched can take longer
    /// than that to start under load (plan revision 108, design notes C7).
    /// </summary>
    public async Task<Ag1.Mcp.Wire.McpServerInfo> InitializeAsync(CancellationToken cancellationToken) =>
        _info = await Client.InitializeAsync(cancellationToken, StartAllowance).ConfigureAwait(false);

    /// <summary>The server's stderr tail, redacted, for an error; empty when it wrote nothing.</summary>
    public override string StderrText(Ag1.Domain.Secrets.Redactor redactor) =>
        Stderr.Written == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{Stderr.Text(redactor)}");

    /// <summary>Whether its process tree still runs.</summary>
    public bool IsRunning => !_process.Completion.IsCompleted;

    /// <summary>Closes the server's input, ends its process tree, and waits for its stderr within a bound; again, it does nothing.</summary>
    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        try
        {
            await _process.StandardInput.DisposeAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The server ended already and its pipe is closed: nothing is left to tell it.
        }

        await _process.DisposeAsync().ConfigureAwait(false);
        try
        {
            // A bound of real time: it guards the Host against a pipe that never closes, whatever clock the client runs on.
            await _pump.WaitAsync(PumpBound, TimeProvider.System).ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is TimeoutException or IOException or ObjectDisposedException)
        {
            // The tree is gone; what stderr still held is not waited for longer.
        }
    }
}
