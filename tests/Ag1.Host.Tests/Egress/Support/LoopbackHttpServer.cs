using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ag1.Host.Tests.Egress.Support;

/// <summary>
/// A plain HTTP/1.1 server on the loopback address, for the last hop of Host-mediated egress in tests (design spec
/// §7.6, "Test seam"). It answers each connection once with what the test set, and keeps every request it read,
/// byte for byte, so that a test can see exactly what the Host sent.
/// </summary>
internal sealed class LoopbackHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<string> _requests = [];
    private readonly List<(int Count, TaskCompletionSource Reached)> _waiting = [];
    private readonly Lock _gate = new();
    private readonly Task _serving;

    public LoopbackHttpServer()
    {
        _listener.Start();
        _serving = ServeAsync();
    }

    /// <summary>The port it listens on.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>What every connection is answered with: the raw bytes of a whole HTTP response.</summary>
    public byte[] Response { get; set; } = Ok("hello");

    /// <summary>When set, answers each request by what it asked (its head and body as text), in place of <see cref="Response"/>.</summary>
    public Func<string, byte[]>? Respond { get; set; }

    /// <summary>When set, the answer waits for it; a test holds a request under way this way.</summary>
    public Task? HoldAnswer { get; set; }

    /// <summary>Completes when a request has been read and is waiting for its answer.</summary>
    public TaskCompletionSource RequestRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Every request read so far, as text (head and body), in order.</summary>
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Completes when at least <paramref name="count"/> requests have been read.</summary>
    public Task ReadAtLeastAsync(int count)
    {
        lock (_gate)
        {
            if (_requests.Count >= count)
            {
                return Task.CompletedTask;
            }

            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Add((count, reached));
            return reached.Task;
        }
    }

    /// <summary>A 200 with <paramref name="body"/> and the headers given.</summary>
    public static byte[] Ok(string body, params string[] headers) => Answer("200 OK", Encoding.UTF8.GetBytes(body), headers);

    /// <summary>A whole response with this status line, body and extra headers.</summary>
    public static byte[] Answer(string status, byte[] body, params string[] headers)
    {
        var head = new StringBuilder();
        head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n");
        foreach (string header in headers)
        {
            head.Append(header).Append("\r\n");
        }

        return [.. Encoding.ASCII.GetBytes(head.Append("\r\n").ToString()), .. body];
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        try
        {
            await _serving;
        }
        catch (Exception ended) when (ended is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The listener was stopped under the accept.
        }

        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
            _ = AnswerAsync(client);
        }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using (client)
        {
            NetworkStream stream = client.GetStream();
            string request = await ReadRequestAsync(stream);
            lock (_gate)
            {
                _requests.Add(request);
                foreach ((int count, TaskCompletionSource reached) in _waiting.Where(waiting => _requests.Count >= waiting.Count))
                {
                    reached.TrySetResult();
                }
            }

            RequestRead.TrySetResult();
            try
            {
                if (HoldAnswer is { } hold)
                {
                    await hold.WaitAsync(_stop.Token);
                }

                await stream.WriteAsync(Respond?.Invoke(request) ?? Response, _stop.Token);
            }
            catch (Exception gone) when (gone is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The Host stopped the request, or the test ended.
            }
        }
    }

    /// <summary>The head up to the empty line, and as many bytes of body as <c>Content-Length</c> names.</summary>
    private async Task<string> ReadRequestAsync(NetworkStream stream)
    {
        var bytes = new List<byte>();
        byte[] one = new byte[1];
        while (!EndsWithEmptyLine(bytes))
        {
            if (await stream.ReadAsync(one, _stop.Token) == 0)
            {
                return Encoding.UTF8.GetString([.. bytes]);
            }

            bytes.Add(one[0]);
        }

        string head = Encoding.ASCII.GetString([.. bytes]);
        string? length = head.Split("\r\n").FirstOrDefault(static line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        int remaining = length is null ? 0 : int.Parse(length["Content-Length:".Length..].Trim(), CultureInfo.InvariantCulture);
        byte[] body = new byte[remaining];
        int read = 0;
        while (read < remaining)
        {
            int got = await stream.ReadAsync(body.AsMemory(read), _stop.Token);
            if (got == 0)
            {
                break;
            }

            read += got;
        }

        return head + Encoding.UTF8.GetString(body, 0, read);
    }

    private static bool EndsWithEmptyLine(List<byte> bytes) =>
        bytes.Count >= 4 && bytes[^4] == '\r' && bytes[^3] == '\n' && bytes[^2] == '\r' && bytes[^1] == '\n';
}
