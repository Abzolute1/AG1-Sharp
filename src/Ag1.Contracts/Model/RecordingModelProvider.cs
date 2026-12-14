using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;

namespace Ag1.Contracts.Model;

/// <summary>
/// A model that is recorded as it answers (P5.4 contract 11; plan revision 66, design notes
/// C1 to C3): a decorator of the model port that writes transcript v1 (P3.4 contract 9), a header and then one line per
/// request with its digest and the events of its answer, redacted by <see cref="TranscriptRedaction"/>. It sees neutral
/// requests and events only, so no authentication header ever reaches it. From the first line redaction changed, every
/// line is written without a digest, since the answers a replay serves differ from those the requests were built on.
/// A line is written when its response ends, complete or not, by opening the recording, appending and closing it, so
/// nothing is held open between requests; a line that cannot be written fails that request and every later one, so a
/// recording never has a gap.
/// </summary>
public sealed class RecordingModelProvider : IModelProvider<ModelRequest, ModelEvent>
{
    private const string LineFeed = "\n";
    private const string Unwritten = "The transcript the owner asked to be recorded could not be written.";

    private readonly IModelProvider<ModelRequest, ModelEvent> _inner;
    private readonly Func<bool, Stream> _open;
    private readonly Redactor _redactor;
    private readonly Lock _gate = new();
    private bool _created;
    private bool _redacted;
    private bool _broken;

    /// <summary>
    /// Records <paramref name="inner"/>, redacting with <paramref name="redactor"/>. <paramref name="open"/> opens the
    /// recording for appending, creating it when its argument is true, which it is for the first line only; each stream
    /// it returns is written, flushed and disposed.
    /// </summary>
    public RecordingModelProvider(IModelProvider<ModelRequest, ModelEvent> inner, Func<bool, Stream> open, Redactor redactor)
    {
        _inner = inner;
        _open = open;
        _redactor = redactor;
    }

    /// <inheritdoc />
    /// <exception cref="ProviderException">With <c>AG1-PRV-022</c>, when this or an earlier line could not be written.</exception>
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_broken)
            {
                throw Failed(inner: null);
            }
        }

        return new Recording(this, request, profile, cancellationToken);
    }

    private static ProviderException Failed(Exception? inner) => inner is null
        ? new(ErrorCodes.TranscriptRecordFailed, Unwritten)
        : new(ErrorCodes.TranscriptRecordFailed, Unwritten, inner);

    private void WriteEarly(ModelRequest request, List<ModelEvent> came)
    {
        try
        {
            Write(request, came);
        }
        catch (ProviderException failed) when (failed.Code == ErrorCodes.TranscriptRecordFailed)
        {
            // Marked already: the next request is refused.
        }
    }

    /// <summary>Appends the line of one answer, and the header before the first; a line is a few kilobytes, written at once.</summary>
    private void Write(ModelRequest request, List<ModelEvent> came)
    {
        lock (_gate)
        {
            if (_broken)
            {
                throw Failed(inner: null);
            }

            (IReadOnlyList<ModelEvent> events, bool changed) = TranscriptRedaction.Apply(came, _redactor);
            _redacted |= changed;
            var entry = new TranscriptEntry(_redacted ? null : ModelCodec.RequestDigest(request), events);
            string lines = (_created ? string.Empty : Transcript.HeaderLine(seed: 0) + LineFeed) + Transcript.EntryLine(entry) + LineFeed;
            try
            {
                using Stream file = _open(!_created);
                _created = true;
                file.Write(Encoding.UTF8.GetBytes(lines));
                file.Flush();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _broken = true;
                throw Failed(error);
            }
        }
    }

    /// <summary>
    /// One response as it is recorded: each event is passed on as it comes, and the line is written when the response
    /// ends, by its end, by an error (which stands) or by its consumer leaving it. It is written by hand rather than as an
    /// async iterator, whose compiled form reads the current thread's id from <c>System.Environment</c>, a type this pure
    /// assembly does not reference (AC-1.03).
    /// </summary>
    private sealed class Recording(RecordingModelProvider owner, ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
        : IAsyncEnumerable<ModelEvent>, IAsyncEnumerator<ModelEvent>
    {
        private readonly List<ModelEvent> _came = [];
        private IAsyncEnumerator<ModelEvent>? _source;
        private CancellationToken _reading;
        private bool _started;
        private bool _ended;

        public ModelEvent Current { get; private set; } = null!;

        public IAsyncEnumerator<ModelEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            if (_started)
            {
                throw new InvalidOperationException("A response is read once.");
            }

            _started = true;
            _reading = cancellationToken;
            return this;
        }

        public async ValueTask<bool> MoveNextAsync()
        {
            if (_ended)
            {
                return false;
            }

            try
            {
                _source ??= owner._inner.StreamAsync(request, profile, cancellationToken).GetAsyncEnumerator(_reading);
                if (await _source.MoveNextAsync().ConfigureAwait(false))
                {
                    Current = _source.Current;
                    _came.Add(Current);
                    return true;
                }
            }
            catch
            {
                // The response ended early by an error: what came is recorded, and the error stands.
                _ended = true;
                owner.WriteEarly(request, _came);
                throw;
            }

            _ended = true;
            owner.Write(request, _came);
            return false;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_ended)
            {
                // The consumer left the response: what came is recorded.
                _ended = true;
                owner.WriteEarly(request, _came);
            }

            if (_source is not null)
            {
                await _source.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
