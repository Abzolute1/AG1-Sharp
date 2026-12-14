using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.LiveSmoke;

/// <summary>
/// What the local trial's model requests pass through (2026-12-04): each chat request's body is written to <c>requests\NNN.json</c>
/// and its answer, byte for byte as the Host reads it, to <c>responses\NNN.sse</c>; and the faults the trial was asked for are put
/// into the stream the Host reads, as a failing network or server would: a wait before the first byte, a stall in the middle, a
/// connection reset, an early end, or a server that cannot be reached. Other requests (the window, the served name, the tokenizer)
/// pass through untouched and unnumbered.
/// </summary>
/// <remarks>
/// A fault is <c>kind:request:value</c>, several separated by commas: <c>wait:2:90</c> (no byte for 90 s), <c>stall:2:90</c> (90 s
/// of silence after the first 2,000 bytes, past the first content), <c>reset:2:3000</c> (an <see cref="IOException"/> after 3,000 bytes), <c>eof:2:3000</c>
/// (the end of the stream after 3,000 bytes), <c>down:2:3</c> (requests 2 to 4 cannot connect).
/// </remarks>
internal sealed class LocalTap : IEgressClient
{
    private readonly IEgressClient _egress;
    private readonly string _directory;
    private readonly IReadOnlyList<(string Kind, int Request, int Value)> _faults;
    private int _count;

    public LocalTap(IEgressClient egress, string directory, string? faults)
    {
        _egress = egress;
        _directory = directory;
        Directory.CreateDirectory(Path.Combine(directory, "requests"));
        Directory.CreateDirectory(Path.Combine(directory, "responses"));
        _faults = [.. (faults ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static one => one.Split(':')).Select(static parts => (parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)))];
    }

    public async Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Uri.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal))
        {
            return await _egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        int number = Interlocked.Increment(ref _count);
        string name = number.ToString("D3", CultureInfo.InvariantCulture);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "requests", name + ".json"), request.Body?.ToArray() ?? [], cancellationToken).ConfigureAwait(false);
        if (_faults.Any(fault => fault.Kind is "down" && number >= fault.Request && number < fault.Request + fault.Value))
        {
            throw new Ag1Exception(ErrorCodes.ProviderConnectFailed, "The request to http://127.0.0.1:8080 failed (trial fault: the server is down).");
        }

        EgressResponse response = await _egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        (string Kind, int Request, int Value)[] fault = [.. _faults.Where(one => one.Request == number && one.Kind is not "down").Take(1)];
        var body = new FaultyBody(response, Path.Combine(_directory, "responses", name + ".sse"), fault.Length == 1 ? fault[0] : null);
        return new EgressResponse(response.Status, response.Headers, body, NoExchange.Instance);
    }

    private sealed class NoExchange : IDisposable
    {
        public static NoExchange Instance { get; } = new();

        public void Dispose()
        {
        }
    }

    private sealed class FaultyBody : Stream
    {
        private readonly EgressResponse _response;
        private readonly FileStream _copy;
        private readonly (string Kind, int Request, int Value)? _fault;
        private long _read;
        private bool _waited;

        public FaultyBody(EgressResponse response, string copy, (string Kind, int Request, int Value)? fault)
        {
            _response = response;
            _copy = new FileStream(copy, FileMode.Create, FileAccess.Write, FileShare.Read);
            _fault = fault;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_fault is { } fault)
            {
                long at = fault.Kind switch { "wait" => 0, "stall" => 2_000, _ => fault.Value };
                if (fault.Kind is "wait" or "stall" && !_waited && _read >= at)
                {
                    _waited = true;
                    await WaitAsync(TimeSpan.FromSeconds(fault.Value), cancellationToken).ConfigureAwait(false);
                }
                else if (fault.Kind is "reset" or "eof" && _read >= at)
                {
                    return fault.Kind is "eof" ? 0 : throw new IOException("Unable to read data from the transport connection: An existing connection was forcibly closed by the remote host (trial fault).");
                }

                if (fault.Kind is "reset" or "eof" or "stall" && buffer.Length > at - _read && at > _read)
                {
                    buffer = buffer[..(int)(at - _read)];
                }
            }

            int read = await _response.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            _read += read;
            await _copy.WriteAsync(buffer[..read], cancellationToken).ConfigureAwait(false);
            await _copy.FlushAsync(cancellationToken).ConfigureAwait(false);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("the trial reads asynchronously");

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask DisposeAsync()
        {
            await _copy.DisposeAsync().ConfigureAwait(false);
            await _response.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _copy.Dispose();
                _response.Body.Dispose();
            }

            base.Dispose(disposing);
        }

        private static async Task WaitAsync(TimeSpan span, CancellationToken cancellationToken)
        {
            var due = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using ITimer timer = TimeProvider.System.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(), due, span, Timeout.InfiniteTimeSpan);
            await due.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
