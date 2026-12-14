using System.Text.Json;
using System.Threading.Channels;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Events;

/// <summary>
/// The stream of events to one connection (design spec §7.1 CO-5, AC-3.12). Journal events are read from the
/// journal by sequence number and sent in order; a client that does not read simply makes this wait, and
/// nothing durable is ever dropped or held in memory for it. Text events wait in a queue of 2,048; when it
/// overflows the oldest are dropped, and the client is told once with <c>resync</c> where the durable events
/// continue.
/// </summary>
internal sealed class Subscription : IAsyncDisposable
{
    /// <summary>How many text events may wait for one subscriber.</summary>
    public const int TextCapacity = 2_048;

    private const int PageSize = 256;

    private readonly IJournalReader _reader;
    private readonly FrameChannel _channel;
    private readonly ulong _requestId;
    private readonly Channel<(string Method, JsonElement Body)> _text;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly CancellationTokenSource _stop = new();
    private Task _pump = Task.CompletedTask;
    private long _next;
    private int _dropped;

    /// <summary>Creates the stream; nothing is sent before <see cref="Start"/>.</summary>
    /// <param name="reader">The journal.</param>
    /// <param name="channel">The connection's channel.</param>
    /// <param name="requestId">The id of the <c>events.subscribe</c> request; every event of the stream carries it.</param>
    /// <param name="next">The sequence number of the first journal event to send.</param>
    public Subscription(IJournalReader reader, FrameChannel channel, ulong requestId, long next)
    {
        _reader = reader;
        _channel = channel;
        _requestId = requestId;
        _next = next;
        _text = Channel.CreateBounded<(string Method, JsonElement Body)>(
            new BoundedChannelOptions(TextCapacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            _ => Interlocked.Exchange(ref _dropped, 1));
    }

    /// <summary>Starts sending. The first thing sent is whatever the journal already holds from the starting point on.</summary>
    public void Start()
    {
        _pump = Task.Run(PumpAsync);
        Wake();
    }

    /// <summary>Notes that there may be something to send.</summary>
    public void Wake() => _wake.Writer.TryWrite(true);

    /// <summary>Queues an event that is not durable. Never waits: when the queue is full the oldest such event is dropped.</summary>
    public void Offer(string method, JsonElement body)
    {
        _text.Writer.TryWrite((method, body));
        Wake();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _pump.ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task PumpAsync()
    {
        try
        {
            while (await _wake.Reader.WaitToReadAsync(_stop.Token).ConfigureAwait(false))
            {
                _wake.Reader.TryRead(out _);
                await SendJournalAsync().ConfigureAwait(false);
                await SendTextAsync().ConfigureAwait(false);
            }
        }
        catch (Exception gone) when (gone is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The subscription was ended, or the connection it writes to is gone.
        }
    }

    private async Task SendJournalAsync()
    {
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await _reader.ReadAsync(new Seq(_next), PageSize, _stop.Token).ConfigureAwait(false);
            foreach (JournalEvent one in page)
            {
                await _channel.WriteAsync(new Envelope(EnvelopeKind.Event, _requestId, UiMethods.JournalEvent, IpcBody.Encode(ToBody(one))), _stop.Token).ConfigureAwait(false);
                _next = one.Seq.Value + 1;
            }

            if (page.Count < PageSize)
            {
                return;
            }
        }
    }

    private async Task SendTextAsync()
    {
        if (Interlocked.Exchange(ref _dropped, 0) == 1)
        {
            await _channel.WriteAsync(new Envelope(EnvelopeKind.Event, _requestId, UiMethods.Resync, IpcBody.Encode(new ResyncBody(_next))), _stop.Token).ConfigureAwait(false);
        }

        while (_text.Reader.TryRead(out (string Method, JsonElement Body) one))
        {
            await _channel.WriteAsync(new Envelope(EnvelopeKind.Event, _requestId, one.Method, one.Body), _stop.Token).ConfigureAwait(false);
        }
    }

    /// <summary>A journal event as a client sees it.</summary>
    public static JournalEventBody ToBody(JournalEvent stored)
    {
        using JsonDocument payload = JsonDocument.Parse(stored.Payload);
        return new JournalEventBody(stored.Seq.Value, stored.Stream.ToString(), stored.StreamSeq, stored.Type, stored.SchemaVersion, stored.OccurredUtc, payload.RootElement.Clone());
    }
}
