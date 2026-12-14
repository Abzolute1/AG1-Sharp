using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The DNS server probe N1 asks (contract 9, revisions 13 and 14, row S-P2-04). It is bound to the loopback address
/// only, answers the run's own name with one A record in TEST-NET-1 (192.0.2.1), refuses every other name, and
/// counts every datagram that reaches it, so that a test can say no query from inside a tier arrived.
/// </summary>
internal sealed class DnsResponder : IAsyncDisposable
{
    private const int HeaderBytes = 12;
    private const ushort TypeA = 1;
    private const ushort ClassInternet = 1;
    private static readonly byte[] Address = [192, 0, 2, 1];

    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;
    private int _queries;

    public DnsResponder()
    {
        Name = $"ag1s-n1-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}.test";
        _socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Port = ((IPEndPoint)_socket.LocalEndPoint!).Port;
        _serving = ServeAsync(_stop.Token);
    }

    /// <summary>The run's name: <c>ag1s-n1-&lt;16 lower-case hex digits&gt;.test</c> (revision 14, Y4).</summary>
    public string Name { get; }

    /// <summary>The loopback port the responder listens on.</summary>
    public int Port { get; }

    /// <summary>How many datagrams reached the responder.</summary>
    public int Queries => Volatile.Read(ref _queries);

    /// <summary>
    /// The answer to one query: the same id and question, an A record for <paramref name="name"/>, and "no such
    /// name" for any other; null for a datagram that is not a single standard query.
    /// </summary>
    public static byte[]? Reply(ReadOnlySpan<byte> query, string name)
    {
        if (query.Length < HeaderBytes || BinaryPrimitives.ReadUInt16BigEndian(query[4..]) != 1 || (query[2] & 0xF8) != 0)
        {
            return null;
        }

        int end = HeaderBytes;
        var asked = new StringBuilder();
        while (end < query.Length && query[end] != 0)
        {
            int length = query[end];
            if (length > 63 || end + 1 + length > query.Length)
            {
                return null;
            }

            asked.Append(asked.Length == 0 ? string.Empty : ".").Append(Encoding.ASCII.GetString(query.Slice(end + 1, length)));
            end += 1 + length;
        }

        if (end + 5 > query.Length)
        {
            return null;
        }

        ReadOnlySpan<byte> question = query[HeaderBytes..(end + 5)];
        ushort type = BinaryPrimitives.ReadUInt16BigEndian(query[(end + 1)..]);
        ushort @class = BinaryPrimitives.ReadUInt16BigEndian(query[(end + 3)..]);
        bool known = string.Equals(asked.ToString(), name, StringComparison.OrdinalIgnoreCase);
        bool answered = known && type == TypeA && @class == ClassInternet;

        byte[] reply = new byte[HeaderBytes + question.Length + (answered ? 16 : 0)];
        query[..2].CopyTo(reply);
        reply[2] = (byte)(0x84 | (query[2] & 0x01)); // a response, authoritative, recursion desired as asked
        reply[3] = (byte)(known ? 0 : 3); // no error, or no such name
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(6), answered ? (ushort)1 : (ushort)0);
        question.CopyTo(reply.AsSpan(HeaderBytes));
        if (answered)
        {
            Span<byte> record = reply.AsSpan(HeaderBytes + question.Length);
            BinaryPrimitives.WriteUInt16BigEndian(record, 0xC00C); // the name of the question
            BinaryPrimitives.WriteUInt16BigEndian(record[2..], TypeA);
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], ClassInternet);
            BinaryPrimitives.WriteUInt32BigEndian(record[6..], 0); // not to be cached
            BinaryPrimitives.WriteUInt16BigEndian(record[10..], (ushort)Address.Length);
            Address.CopyTo(record[12..]);
        }

        return reply;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _socket.Dispose();
        await _serving;
        _stop.Dispose();
    }

    private async Task ServeAsync(CancellationToken stop)
    {
        byte[] buffer = new byte[512];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                SocketReceiveFromResult received = await _socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), stop);
                Interlocked.Increment(ref _queries);
                if (Reply(buffer.AsSpan(0, received.ReceivedBytes), Name) is { } reply)
                {
                    await _socket.SendToAsync(reply, SocketFlags.None, received.RemoteEndPoint, stop);
                }
            }
            catch (SocketException) when (!stop.IsCancellationRequested)
            {
                // A sender that has gone is reported on the next receive; keep receiving.
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }
}
