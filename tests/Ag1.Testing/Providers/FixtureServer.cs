using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ag1.Testing.Providers;

/// <summary>
/// A loopback HTTP/1.1 server for the provider tests (design spec P5.11 step 2; plan revision 61,
/// design notes C3). It listens on 127.0.0.1 only, on a port of its own, since every firewall
/// profile here notifies on listen. Each connection is answered once, with the next scripted answer or the last one
/// again, or with what a responder makes of the request (plan revision 68, C5): a status line, headers, then the body
/// in the given chunks, each flushed, and the connection closed. Every request is kept as it was read.
/// </summary>
public sealed class FixtureServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly List<FixtureRequest> _requests = [];
    private readonly Queue<FixtureAnswer> _answers = new();
    private readonly Task _serving;
    private FixtureAnswer _last = FixtureAnswer.Text(200, "ok");
    private Func<FixtureRequest, FixtureAnswer>? _responder;

    public FixtureServer() : this(0)
    {
    }

    public FixtureServer(int port)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        _serving = ServeAsync();
    }

    /// <summary>The origin to register and to put in a local profile, such as <c>http://127.0.0.1:50123</c>.</summary>
    public string Origin => "http://127.0.0.1:" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The port it listens on.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Every request read, in order.</summary>
    public IReadOnlyList<FixtureRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Adds the next answer; once the queue is empty the last answer is given again.</summary>
    public FixtureServer Answer(FixtureAnswer answer)
    {
        lock (_gate)
        {
            _answers.Enqueue(answer);
        }

        return this;
    }

    /// <summary>
    /// Answers every later request with what <paramref name="responder"/> makes of it, in place of the scripted answers.
    /// A responder that throws is answered with a 500 that says so.
    /// </summary>
    public FixtureServer Respond(Func<FixtureRequest, FixtureAnswer> responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        lock (_gate)
        {
            _responder = responder;
        }

        return this;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        _listener.Dispose();
        try
        {
            await _serving;
        }
        catch (Exception ended) when (ended is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }

        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
            await using NetworkStream stream = client.GetStream();
            FixtureRequest? request = await ReadAsync(stream, _stop.Token);
            if (request is null)
            {
                continue;
            }

            FixtureAnswer? answer = null;
            Func<FixtureRequest, FixtureAnswer>? responder;
            lock (_gate)
            {
                _requests.Add(request);
                responder = _responder;
                if (responder is null)
                {
                    answer = _answers.TryDequeue(out FixtureAnswer? next) ? _last = next : _last;
                }
            }

            answer ??= Answered(responder!, request);

            await WriteAsync(stream, answer, _stop.Token);
        }
    }

    private static FixtureAnswer Answered(Func<FixtureRequest, FixtureAnswer> responder, FixtureRequest request)
    {
        try
        {
            return responder(request);
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            return FixtureAnswer.Text(500, "the fixture server's responder failed: " + failed.Message);
        }
    }

    private static async Task<FixtureRequest?> ReadAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var head = new List<byte>();
        byte[] one = new byte[1];
        while (!EndsWithBlankLine(head))
        {
            if (await stream.ReadAsync(one, cancellationToken) == 0)
            {
                return null;
            }

            head.Add(one[0]);
        }

        string[] lines = Encoding.ASCII.GetString([.. head]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        string[] start = lines[0].Split(' ');
        var headers = lines.Skip(1).Select(static line => line.Split(':', 2)).Select(static pair => new KeyValuePair<string, string>(pair[0].Trim(), pair[1].Trim())).ToList();
        int length = headers.Where(static header => string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            .Select(static header => int.Parse(header.Value, System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return new FixtureRequest(start[0], start[1], headers, body);
    }

    private static bool EndsWithBlankLine(List<byte> head) =>
        head.Count >= 4 && head[^4] == '\r' && head[^3] == '\n' && head[^2] == '\r' && head[^1] == '\n';

    private static async Task WriteAsync(NetworkStream stream, FixtureAnswer answer, CancellationToken cancellationToken)
    {
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(answer.Status.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(' ').Append(answer.Reason).Append("\r\n");
        foreach (KeyValuePair<string, string> header in answer.Headers)
        {
            head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        }

        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), cancellationToken);
        for (int index = 0; index < answer.Chunks.Count; index++)
        {
            if (answer.BeforeChunk is { } gate)
            {
                await gate(index, cancellationToken);
            }

            byte[] chunk = answer.Chunks[index];
            await stream.WriteAsync(chunk, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
    }
}
