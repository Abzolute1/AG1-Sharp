using Ag1.Contracts.Ipc;
using Ag1.Testing;

namespace Ag1.Contracts.Tests.Ipc;

public sealed class ChannelLifetimeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Closing_with_a_write_in_flight_releases_every_queued_writer_without_starting_another_frame()
    {
        var output = new HeldWrite();
        var channel = new FrameChannel(Stream.Null, output);
        Task first = channel.WriteAsync(new Envelope(EnvelopeKind.Cancel, 1), Ct).AsTask();
        await output.Started.Task.WaitAsync(Limit, Ct);
        Task[] waiting = [.. Enumerable.Range(2, 16).Select(i => channel.WriteAsync(new Envelope(EnvelopeKind.Cancel, (ulong)i), Ct).AsTask())];
        try
        {
            await channel.DisposeAsync();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => Task.WhenAll(waiting).WaitAsync(Limit, Ct));
            Assert.All(waiting, task => Assert.IsType<ObjectDisposedException>(task.Exception?.InnerException));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => channel.WriteAsync(new Envelope(EnvelopeKind.Cancel, 18), Ct).AsTask());
            Assert.Equal(1, output.Writes);
        }
        finally
        {
            output.Release.TrySetResult();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => first.WaitAsync(Limit, Ct));
            await channel.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_fault_in_an_event_handler_is_observable_and_never_strands_a_request()
    {
        await using var wire = new Duplex();
        RpcClient client = await RpcClient.ConnectAsync(wire, IpcProtocol.OwnerRole, "tests", new SeededRandomSource(5),
            static _ => throw new InvalidOperationException("event handler"), Ct);
        try
        {
            Task[] waiting = [.. Enumerable.Range(1, 4).Select(_ => client.CallAsync<EmptyBody, EmptyBody>("test.read", new EmptyBody(), Ct))];
            wire.Signal.TrySetResult();
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.Completion.WaitAsync(Limit, Ct));
            await Assert.ThrowsAsync<HostCallException>(() => Task.WhenAll(waiting).WaitAsync(Limit, Ct));
            Assert.All(waiting, task => Assert.IsType<HostCallException>(task.Exception?.InnerException));
            await Assert.ThrowsAsync<HostCallException>(() => client.CallAsync<EmptyBody, EmptyBody>("test.read", new EmptyBody(), Ct));
        }
        finally
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.DisposeAsync().AsTask());
        }
    }

    private sealed class HeldWrite : MemoryStream
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Writes { get; private set; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes++;
            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    private sealed class Duplex : MemoryStream
    {
        private static readonly byte[] Hello = EnvelopeCodec.EncodeFrame(Handshake.CreateHello(0, IpcProtocol.HostRole, "tests", new SeededRandomSource(1)));
        private static readonly byte[] Ack = EnvelopeCodec.EncodeFrame(Handshake.CreateHelloAck(0, IpcProtocol.Version, new SeededRandomSource(2)));

        public Duplex()
            : base([.. Hello, .. Ack, .. EnvelopeCodec.EncodeFrame(new Envelope(EnvelopeKind.Event, 1, "test.event"))])
        {
        }

        public TaskCompletionSource Signal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position >= Hello.Length + Ack.Length)
            {
                await Signal.Task.WaitAsync(cancellationToken);
            }

            return await base.ReadAsync(buffer, cancellationToken);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
