using System.Net;
using System.Net.Sockets;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Testing.Secrets;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// The provider egress's connections (audit 2026-12-02, P5 and P10): each checked address is tried in turn, the next one when the
/// earlier attempts failed or have run for the stagger, and the first to connect wins; one handler per origin is kept, so that the
/// next request reuses the connection, until its lifetime ends or the name no longer resolves to the address it is pinned to; a
/// handler that is retired while an answer runs on it is disposed when that answer is done.
/// </summary>
public sealed class ProviderPoolTests : IAsyncDisposable
{
    private const string Remote = "https://api.example.com";

    private readonly KeepAliveServer _server = new();
    private readonly ScriptedResolver _resolver = new();
    private readonly InMemoryVault _vault = new(new Redactor());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task An_address_that_refuses_is_passed_over_for_the_next_checked_one()
    {
        _resolver.Answer("api.example.com", "93.184.215.14", "93.184.215.15");
        var connector = new Scripted(_server, refuse: IPAddress.Parse("93.184.215.14"));
        ProviderEgress egress = Egress(connector, TimeProvider.System);

        Assert.Equal("ok", await SendAsync(egress));
        Assert.Equal([IPAddress.Parse("93.184.215.14"), IPAddress.Parse("93.184.215.15")], connector.Calls);
    }

    [Fact]
    public async Task An_address_that_does_not_answer_is_joined_by_the_next_one_after_the_stagger_and_the_first_to_connect_wins()
    {
        _resolver.Answer("api.example.com", "93.184.215.14", "93.184.215.15");
        var time = new FakeTimeProvider();
        var connector = new Scripted(_server, hang: IPAddress.Parse("93.184.215.14"));
        ProviderEgress egress = Egress(connector, time);

        Task<string> sent = SendAsync(egress);
        await connector.Hanging.Task.WaitAsync(Ct);
        Assert.Single(connector.Calls);
        time.Advance(ProviderPool.Stagger);

        Assert.Equal("ok", await sent.WaitAsync(TimeSpan.FromSeconds(30), Ct));
        Assert.Equal([IPAddress.Parse("93.184.215.14"), IPAddress.Parse("93.184.215.15")], connector.Calls);
        await connector.Abandoned.Task.WaitAsync(Ct);
    }

    [Fact]
    public async Task Every_checked_address_failing_fails_the_request_as_one_that_never_connected()
    {
        _resolver.Answer("api.example.com", "93.184.215.14", "93.184.215.15");
        var connector = new Scripted(_server, refuse: null, refuseAll: true);
        ProviderEgress egress = Egress(connector, TimeProvider.System);

        Ag1Exception failed = await Assert.ThrowsAsync<Ag1Exception>(() => SendAsync(egress));

        Assert.Equal(ErrorCodes.ProviderConnectFailed, failed.Code);
        Assert.Equal(2, connector.Calls.Count);
    }

    [Fact]
    public async Task The_next_request_reuses_the_connection_until_the_lifetime_ends()
    {
        // Each request resolves the name again, as every request does; the answer stays the same.
        for (int request = 0; request < 4; request++)
        {
            _resolver.Answer("api.example.com", "93.184.215.14");
        }

        var time = new FakeTimeProvider();
        var connector = new Scripted(_server);
        ProviderEgress egress = Egress(connector, time);

        string[] answers = [await SendAsync(egress), await SendAsync(egress), await SendAsync(egress)];
        int reused = _server.Connections;
        time.Advance(ProviderPool.Lifetime);
        string late = await SendAsync(egress);

        Assert.Equal(["ok", "ok", "ok", "ok"], [.. answers, late]);
        Assert.Equal(4, _server.Requests);
        Assert.Equal(1, reused);
        Assert.Equal(2, _server.Connections);
        Assert.Equal(2, connector.Calls.Count);
    }

    [Fact]
    public async Task A_name_that_resolves_elsewhere_gets_a_new_handler_pinned_to_its_new_address()
    {
        _resolver.Answer("api.example.com", "93.184.215.14");
        var connector = new Scripted(_server);
        ProviderEgress egress = Egress(connector, TimeProvider.System);

        await SendAsync(egress);
        _resolver.Answer("api.example.com", "93.184.215.99");
        await SendAsync(egress);

        Assert.Equal([IPAddress.Parse("93.184.215.14"), IPAddress.Parse("93.184.215.99")], connector.Calls);
        Assert.Equal(2, _server.Connections);
    }

    [Fact]
    public void A_handler_retired_while_an_answer_runs_on_it_is_disposed_when_the_answer_is_done()
    {
        var time = new FakeTimeProvider();
        using var pool = new ProviderPool(time);
        IPAddress[] addresses = [IPAddress.Parse("93.184.215.14")];
        Func<IPAddress, CancellationToken, ValueTask<Stream>> Never = static (_, _) => ValueTask.FromException<Stream>(new IOException("not used"));

        ProviderPool.Lease running = pool.Rent(Remote, addresses, Never);
        ProviderPool.Lease again = pool.Rent(Remote, addresses, Never);
        Assert.Same(running.Handler, again.Handler);
        again.Dispose();
        time.Advance(ProviderPool.Lifetime);
        ProviderPool.Lease fresh = pool.Rent(Remote, addresses, Never);

        Assert.NotSame(running.Handler, fresh.Handler);
        Assert.Equal((1, 1), pool.Count);
        running.Dispose();
        running.Dispose();
        Assert.Equal((1, 0), pool.Count);
        fresh.Dispose();
        Assert.Equal((1, 0), pool.Count);
    }

    private ProviderEgress Egress(IProviderConnector connector, TimeProvider time) => new(_resolver, connector, _vault, Redactor.Shared, time, offline: false, []);

    /// <summary>Sends a request to the remote origin and reads the answer whole, which gives its connection back.</summary>
    private static async Task<string> SendAsync(ProviderEgress egress)
    {
        var request = new EgressRequest("POST", new Uri(Remote + "/v1/messages"), [new("content-type", "application/json")], [], Encoding.UTF8.GetBytes("{}"), new EgressScope([Remote], Local: false));
        await using EgressResponse response = await egress.SendAsync(request, Ct);
        using var reader = new StreamReader(response.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(Ct);
    }

    /// <summary>Leads every connection to the keep-alive server, plain, unless the address is to refuse or to hang.</summary>
    private sealed class Scripted(KeepAliveServer server, IPAddress? refuse = null, IPAddress? hang = null, bool refuseAll = false) : IProviderConnector
    {
        private readonly Lock _gate = new();
        private readonly List<IPAddress> _calls = [];

        public IReadOnlyList<IPAddress> Calls
        {
            get
            {
                lock (_gate)
                {
                    return [.. _calls];
                }
            }
        }

        public TaskCompletionSource Hanging { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Abandoned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _calls.Add(address);
            }

            if (refuseAll || address.Equals(refuse))
            {
                throw new IOException("connection refused");
            }

            if (address.Equals(hang))
            {
                Hanging.TrySetResult();
                var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await using (cancellationToken.Register(() => never.TrySetCanceled(cancellationToken)))
                {
                    try
                    {
                        await never.Task;
                    }
                    finally
                    {
                        Abandoned.TrySetResult();
                    }
                }
            }

            return await new ProviderConnector().ConnectAsync(IPAddress.Loopback, server.Port, host, secure: false, cancellationToken);

        }
    }

    /// <summary>An HTTP/1.1 server that keeps each connection open and answers every request on it with <c>ok</c>.</summary>
    private sealed class KeepAliveServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serving;
        private int _connections;
        private int _requests;

        public KeepAliveServer()
        {
            _listener.Start();
            _serving = Task.Run(AcceptAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public int Connections => Volatile.Read(ref _connections);

        public int Requests => Volatile.Read(ref _requests);

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            _listener.Dispose();
            try
            {
                await _serving;
            }
            catch (Exception stopped) when (stopped is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }

            _stop.Dispose();
        }

        private async Task AcceptAsync()
        {
            var connections = new List<Task>();
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    Interlocked.Increment(ref _connections);
                    connections.Add(ServeAsync(client));
                }
            }
            finally
            {
                await Task.WhenAll(connections);
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    NetworkStream stream = client.GetStream();
                    while (await ReadRequestAsync(stream))
                    {
                        Interlocked.Increment(ref _requests);
                        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\n\r\nok"u8.ToArray(), _stop.Token);
                    }
                }
                catch (Exception ended) when (ended is IOException or OperationCanceledException or ObjectDisposedException)
                {
                }
            }
        }

        /// <summary>Reads one request's head and body; false when the client closed the connection.</summary>
        private async Task<bool> ReadRequestAsync(NetworkStream stream)
        {
            var head = new List<byte>();
            byte[] one = new byte[1];
            while (head.Count < 4 || head[^4] != '\r' || head[^3] != '\n' || head[^2] != '\r' || head[^1] != '\n')
            {
                if (await stream.ReadAsync(one, _stop.Token) == 0)
                {
                    return false;
                }

                head.Add(one[0]);
            }

            string text = Encoding.ASCII.GetString([.. head]);
            int length = text.Split("\r\n").Where(static line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                .Select(static line => int.Parse(line["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
            await stream.ReadExactlyAsync(new byte[length], _stop.Token);
            return true;
        }
    }
}
