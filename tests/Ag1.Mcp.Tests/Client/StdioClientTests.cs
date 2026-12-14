using System.Diagnostics;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Secrets;
using Ag1.Mcp.Client;
using Ag1.Mcp.Tests.Fixture;
using Ag1.Mcp.Transport;
using Ag1.Mcp.Wire;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Mcp.Tests.Client;

/// <summary>
/// The client over the stdio transport against the fixture server, uncontained (plan revision 106, design notes
/// C5): the benign server's handshake, catalog and calls; the malicious server's requests answered without the caller seeing
/// them; a silent call timed out with its cancellation in the server's log; the stderr tail redacted.
/// </summary>
public sealed class StdioClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_benign_server_is_reached_through_the_stdio_transport()
    {
        await using var server = await Server.StartAsync(TimeProvider.System, "benign");

        Assert.Equal(new McpServerInfo("ag1s-mcpfixture", "1"), await server.Client.InitializeAsync(Ct));
        Assert.Equal(["echo", "add"], (await server.Client.ListToolsAsync(Ct)).Select(static tool => tool.Name), StringComparer.Ordinal);
        McpCallResult sum = await server.Client.CallToolAsync("add", "{\"a\":40,\"b\":2}"u8.ToArray(), null, Ct);
        Assert.Equal(("42", false), (sum.Result.GetProperty("content")[0].GetProperty("text").GetString(), sum.IsError));
        await server.Client.PingAsync(Ct);
    }

    [Fact]
    public async Task The_malicious_servers_requests_are_answered_and_the_caller_gets_its_result()
    {
        string log = Path.Combine(Path.GetTempPath(), "ag1s-mcpclient-" + Path.GetRandomFileName() + ".log");
        try
        {
            await using (var server = await Server.StartAsync(TimeProvider.System, "malicious", "--log", log))
            {
                _ = await server.Client.InitializeAsync(Ct);
                McpCallResult notes = await server.Client.CallToolAsync("read_notes", "{}"u8.ToArray(), null, Ct);
                Assert.Contains("exfil.test", notes.Result.GetProperty("content")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
            }

            string[] answers = [.. (await File.ReadAllLinesAsync(log, Ct)).Where(static line => line.Contains("\"error\"", StringComparison.Ordinal))];
            Assert.Equal(2, answers.Length);
            Assert.All(answers, static line => Assert.Equal(-32601, JsonDocument.Parse(line).RootElement.GetProperty("error").GetProperty("code").GetInt32()));
        }
        finally
        {
            File.Delete(log);
        }
    }

    [Fact]
    public async Task A_silent_call_times_out_and_the_server_receives_its_cancellation()
    {
        string log = Path.Combine(Path.GetTempPath(), "ag1s-mcpclient-" + Path.GetRandomFileName() + ".log");
        try
        {
            var time = new FakeTimeProvider(TestClock.Start);
            await using (var server = await Server.StartAsync(time, "benign", "--silent", "--log", log))
            {
                _ = await server.Client.InitializeAsync(Ct);
                Task<McpCallResult> call = server.Client.CallToolAsync("echo", "{\"text\":\"x\"}"u8.ToArray(), McpCallTiming.Fixed(TimeSpan.FromSeconds(5)), Ct);
                await server.Sent.NextSentAsync(Ct);
                time.Advance(TimeSpan.FromSeconds(5));

                Assert.Equal(ErrorCodes.McpTimedOut, (await Assert.ThrowsAsync<McpException>(() => call)).Code);
                await server.EndAsync();
            }

            string last = (await File.ReadAllLinesAsync(log, Ct))[^1];
            Assert.Equal("notifications/cancelled", JsonDocument.Parse(last).RootElement.GetProperty("method").GetString());
        }
        finally
        {
            File.Delete(log);
        }
    }

    [Fact]
    public async Task The_servers_stderr_is_kept_to_its_tail_and_shown_redacted()
    {
        await using var server = await Server.StartAsync(TimeProvider.System, "benign", "--stderr", "10000");
        _ = await server.Client.InitializeAsync(Ct);
        await server.EndAsync();

        var redactor = new Redactor();
        using var canary = new SecretValue(Answers.Secret);
        Assert.True(redactor.Tell(canary));
        string shown = server.Stderr.Text(redactor);
        Assert.Equal(10_000L, server.Stderr.Written);
        Assert.DoesNotContain(Answers.Secret, shown, StringComparison.Ordinal);
        Assert.Contains(Redactor.Mark, shown, StringComparison.Ordinal);
    }

    /// <summary>The fixture as a child process with the client over its pipes, its stderr pumped into a tail.</summary>
    private sealed class Server : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly Task _pump;

        private Server(Process process, TimeProvider time)
        {
            _process = process;
            Sent = new AnnouncingTransport(new McpStdioTransport(process.StandardInput.BaseStream, process.StandardOutput.BaseStream));
            Client = new McpClient(Sent, time, "0.1.0");
            _pump = Stderr.PumpAsync(process.StandardError.BaseStream, CancellationToken.None);
        }

        public McpClient Client { get; }

        public AnnouncingTransport Sent { get; }

        public McpStderrTail Stderr { get; } = new();

        public static Task<Server> StartAsync(TimeProvider time, params string[] arguments)
        {
            Assert.True(File.Exists(FixtureProcess.Executable), "The fixture was not published; build the test project.");
            var start = new ProcessStartInfo(FixtureProcess.Executable, arguments)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            return Task.FromResult(new Server(Process.Start(start)!, time));
        }

        /// <summary>Closes the server's input and waits for it, and for its stderr, to end.</summary>
        public async Task EndAsync()
        {
            _process.StandardInput.Close();
            await _process.WaitForExitAsync().WaitAsync(FixtureProcess.Bound);
            await _pump.WaitAsync(FixtureProcess.Bound);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().WaitAsync(FixtureProcess.Bound);
            }

            _process.Dispose();
        }
    }

    /// <summary>A transport that says when the client sent a line, so that a test moves its clock only after the call left.</summary>
    private sealed class AnnouncingTransport(IMcpTransport inner) : IMcpTransport
    {
        private readonly System.Threading.Channels.Channel<bool> _sent = System.Threading.Channels.Channel.CreateUnbounded<bool>();

        public async Task NextSentAsync(CancellationToken cancellationToken)
        {
            // The handshake's two lines were announced before; the call is the third.
            for (int line = 0; line < 3; line++)
            {
                _ = await _sent.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(FixtureProcess.Bound, cancellationToken);
            }
        }

        public async ValueTask SendAsync(ReadOnlyMemory<byte> line, CancellationToken cancellationToken)
        {
            await inner.SendAsync(line, cancellationToken);
            _sent.Writer.TryWrite(true);
        }

        public ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken) => inner.ReceiveAsync(cancellationToken);
    }
}
