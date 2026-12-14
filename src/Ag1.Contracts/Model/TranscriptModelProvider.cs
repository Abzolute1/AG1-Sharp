using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;

namespace Ag1.Contracts.Model;

/// <summary>
/// A model that answers from a transcript (design spec P3.4 contract 9): the n-th request gets the n-th
/// recorded response. In strict mode a request whose digest is not the one recorded is refused, so a run that
/// drifts from its recording stops at the first request that differs.
/// </summary>
public sealed class TranscriptModelProvider : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly Transcript _transcript;
    private readonly bool _strict;
    private int _served;

    /// <summary>Creates a provider that plays <paramref name="transcript"/>.</summary>
    public TranscriptModelProvider(Transcript transcript, bool strict)
    {
        _transcript = transcript;
        _strict = strict;
    }

    /// <summary>How many requests have been answered.</summary>
    public int RequestsServed => Volatile.Read(ref _served);

    /// <inheritdoc />
    /// <exception cref="ProviderException">The transcript has no further response.</exception>
    /// <exception cref="TranscriptMismatchException">Strict mode, and the request's digest is not the recorded one.</exception>
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        int number = Interlocked.Increment(ref _served);
        if (number > _transcript.Entries.Count)
        {
            throw new ProviderException(ErrorCodes.TranscriptExhausted, $"The transcript answers {_transcript.Entries.Count} requests; this is request {number}.");
        }

        TranscriptEntry entry = _transcript.Entries[number - 1];
        if (_strict && entry.ExpectRequestDigest is { } expected)
        {
            Sha256Digest actual = ModelCodec.RequestDigest(request);
            if (actual != expected)
            {
                throw new TranscriptMismatchException(number, expected, actual, ModelCodec.Describe(request));
            }
        }

        return entry.Respond.ToAsyncEnumerable();
    }
}
