using System.Net;
using System.Net.Sockets;

namespace Ag1.Host.Tests.Egress.Support;

/// <summary>
/// A loopback peer that does not speak TLS: it answers every connection at once with a few bytes of plain HTTP and
/// closes it, without waiting to read anything, so that a TLS client is answered and not left waiting.
/// </summary>
internal sealed class PlainPeer : IAsyncDisposable
{
    private static readonly byte[] Answer = "HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray();

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;

    public PlainPeer()
    {
        _listener.Start();
        _serving = ServeAsync();
    }

    /// <summary>The port it listens on.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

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
            using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
            try
            {
                await client.GetStream().WriteAsync(Answer, _stop.Token);
            }
            catch (Exception gone) when (gone is IOException or SocketException)
            {
                // The client went first.
            }
        }
    }
}
