using System.Diagnostics;
using System.Text;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Fixture;

/// <summary>
/// The fixture server as a plain child process, uncontained, driven through step 1's codec (plan revision 105,
/// design notes C4). Every wait is bounded, and the process is ended when the test ends, whatever happened.
/// </summary>
internal sealed class FixtureProcess : IAsyncDisposable
{
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly McpFrameReader _reader;
    private readonly Task<string> _errors;
    private long _nextId;

    private FixtureProcess(Process process)
    {
        _process = process;
        _reader = new McpFrameReader(process.StandardOutput.BaseStream);
        _errors = process.StandardError.ReadToEndAsync();
    }

    /// <summary>The published fixture beside the tests.</summary>
    public static string Executable => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    /// <summary>Starts the fixture with <paramref name="arguments"/>.</summary>
    public static FixtureProcess Start(params string[] arguments)
    {
        Assert.True(File.Exists(Executable), $"The fixture was not published to '{Executable}'; build the test project.");
        var start = new ProcessStartInfo(Executable, arguments)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        return new FixtureProcess(Process.Start(start)!);
    }

    /// <summary>Sends one request and returns its id.</summary>
    public async Task<McpId> RequestAsync(string method, string? parameters, CancellationToken cancellationToken)
    {
        McpId id = McpId.Of(++_nextId);
        await SendAsync(McpWriter.Request(id, method, parameters is null ? [] : Encoding.UTF8.GetBytes(parameters)), cancellationToken);
        return id;
    }

    /// <summary>Sends one line as it is.</summary>
    public async Task SendAsync(byte[] line, CancellationToken cancellationToken)
    {
        await _process.StandardInput.BaseStream.WriteAsync(line, cancellationToken);
        await _process.StandardInput.BaseStream.FlushAsync(cancellationToken);
    }

    /// <summary>The next line the fixture wrote, or null when it ended.</summary>
    public async Task<byte[]?> ReadLineAsync(CancellationToken cancellationToken) =>
        await _reader.ReadAsync(cancellationToken).AsTask().WaitAsync(Bound, cancellationToken);

    /// <summary>The next message the fixture wrote.</summary>
    public async Task<McpMessage> ReadAsync(CancellationToken cancellationToken) =>
        McpMessage.Parse(await ReadLineAsync(cancellationToken) ?? throw new InvalidOperationException("the fixture ended"));

    /// <summary>Completes the handshake and returns what the server said of itself.</summary>
    public async Task<McpServerInfo> InitializeAsync(CancellationToken cancellationToken)
    {
        McpId id = McpId.Of(++_nextId);
        await SendAsync(McpWriter.Request(id, McpProtocol.Initialize, McpHandshake.InitializeParams("0.1.0")), cancellationToken);
        McpMessage message;
        do
        {
            // A server's notifications before its answer are ignored, as a client does.
            message = await ReadAsync(cancellationToken);
        }
        while (message is McpNotification);

        McpResponse response = Assert.IsType<McpResponse>(message);
        Assert.Equal(id, response.Id);
        McpServerInfo info = McpHandshake.ReadInitializeResult(response.Result!.Value);
        await SendAsync(McpWriter.Notification(McpProtocol.Initialized, []), cancellationToken);
        return info;
    }

    /// <summary>Closes the fixture's input, waits for it to end, and returns its exit code and what it wrote on stderr.</summary>
    public async Task<(int ExitCode, string Errors)> EndAsync(CancellationToken cancellationToken)
    {
        _process.StandardInput.Close();
        await _process.WaitForExitAsync(cancellationToken).WaitAsync(Bound, cancellationToken);
        return (_process.ExitCode, await _errors.WaitAsync(Bound, cancellationToken));
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync().WaitAsync(Bound);
        }

        _process.Dispose();
    }
}
