using System.Net;
using System.Net.Sockets;
using Ag1.Host.Egress;

namespace Ag1.Host.Tests.Egress.Support;

/// <summary>
/// A connector that leads every address the Host checked to a loopback server, and remembers each address and
/// name it was asked for. It adds no TLS: what is tested is where the Host sends the bytes and which bytes.
/// </summary>
internal sealed class LoopbackConnector(LoopbackHttpServer server) : IEgressConnector
{
    private readonly Lock _gate = new();
    private readonly List<(IPAddress Address, string Host)> _connected = [];

    /// <summary>When true, every connection fails as a refused one would.</summary>
    public bool Refuse { get; set; }

    /// <summary>Every address and name a connection was asked for, in order.</summary>
    public IReadOnlyList<(IPAddress Address, string Host)> Connected
    {
        get
        {
            lock (_gate)
            {
                return [.. _connected];
            }
        }
    }

    public async Task<Stream> ConnectAsync(IPAddress address, string host, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _connected.Add((address, host));
        }

        if (Refuse)
        {
            throw new SocketException((int)SocketError.ConnectionRefused);
        }

        TcpClient? client = new(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, cancellationToken);
            var stream = new OwningStream(client);
            client = null;
            return stream;
        }
        finally
        {
            // Owned by the stream once it exists.
            client?.Dispose();
        }
    }

    /// <summary>The client's stream, which ends the client when it is closed.</summary>
    private sealed class OwningStream(TcpClient client) : Stream
    {
        private readonly NetworkStream _inner = client.GetStream();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() => _inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => _inner.WriteAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                client.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
