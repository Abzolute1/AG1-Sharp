using System.Net;
using System.Net.Sockets;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// Keeps trying to connect to a loopback port until a connection is made or it is disposed, so that a probe
/// which listens there has every chance to accept one (probe N4). Each attempt is given a bounded time, which
/// is also what spaces the attempts: on Windows an attempt that nothing answers, or that is refused, takes longer
/// than that to come back. A socket that connected to itself is no knock (plan revision 18): Windows allows such a
/// connection on the loopback address, so it is counted apart and the knocking goes on.
/// </summary>
internal sealed class Knocker : IAsyncDisposable
{
    private static readonly TimeSpan AttemptLimit = TimeSpan.FromMilliseconds(250);

    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _knocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Func<string> _probeRow;
    private readonly Task _knocking;
    private int _connections;
    private int _selfConnections;
    private string? _knock;

    /// <summary>Starts knocking at once.</summary>
    /// <param name="port">The loopback port to knock at.</param>
    /// <param name="probeRow">The row the probe last reported, read when a knock gets through.</param>
    public Knocker(int port, Func<string> probeRow)
    {
        _probeRow = probeRow;
        _knocking = KnockAsync(port, _stop.Token);
    }

    /// <summary>1 when a knock got through, else 0.</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary>How many attempts ended in a connection of the knocking socket to itself, which is no knock.</summary>
    public int SelfConnections => Volatile.Read(ref _selfConnections);

    /// <summary>For a knock that got through: its two ends and the row the probe had last reported; else null.</summary>
    public string? Knock => Volatile.Read(ref _knock);

    /// <summary>Completes when a knock got through.</summary>
    public Task Knocked => _knocked.Task;

    /// <summary>Whether a connection's two ends are one address and port: a socket connected to itself.</summary>
    public static bool IsSelfConnection(EndPoint? local, EndPoint? remote) => local is not null && local.Equals(remote);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _knocking;
        _stop.Dispose();
    }

    private async Task KnockAsync(int port, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop);
            attempt.CancelAfter(AttemptLimit);
            try
            {
                await client.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), attempt.Token);
            }
            catch (SocketException)
            {
                // Refused: nobody listens there yet. Try again.
                continue;
            }
            catch (OperationCanceledException)
            {
                // No answer within the time of one attempt, or the knocking is over.
                continue;
            }

            if (IsSelfConnection(client.LocalEndPoint, client.RemoteEndPoint))
            {
                Interlocked.Increment(ref _selfConnections);
                continue;
            }

            Volatile.Write(ref _knock, $"{client.LocalEndPoint} to {client.RemoteEndPoint} while the probe was at {_probeRow()}");
            Interlocked.Increment(ref _connections);
            _knocked.TrySetResult();
            return;
        }
    }
}
