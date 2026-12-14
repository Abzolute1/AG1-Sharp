using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Testing.Models;

/// <summary>
/// The deterministic model of the tests (design spec §5.4, §10.4): it answers from a transcript and remembers
/// every request it was sent. Strict by default: a request whose digest is not the recorded one fails the test.
/// </summary>
public sealed class FakeModelProvider : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly TranscriptModelProvider _player;
    private readonly Lock _gate = new();
    private readonly List<ModelRequest> _requests = [];

    /// <summary>Creates a model that plays <paramref name="transcript"/>.</summary>
    public FakeModelProvider(Transcript transcript, bool strict = true)
    {
        Transcript = transcript;
        _player = new TranscriptModelProvider(transcript, strict);
    }

    /// <summary>The transcript being played.</summary>
    public Transcript Transcript { get; }

    /// <summary>Every request received so far, in order.</summary>
    public IReadOnlyList<ModelRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>A model that plays the transcript file at <paramref name="path"/>.</summary>
    public static FakeModelProvider FromFile(string path, bool strict = true) => new(Transcript.Parse(File.ReadAllText(path)), strict);

    /// <summary>A model that gives <paramref name="responses"/> in order and checks no digest.</summary>
    public static FakeModelProvider Answering(params IReadOnlyList<ModelEvent>[] responses) =>
        new(new Transcript(seed: 1, [.. responses.Select(static events => new TranscriptEntry(null, events))]));

    /// <inheritdoc />
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _requests.Add(request);
        }

        return _player.StreamAsync(request, profile, cancellationToken);
    }

    /// <summary>
    /// The transcript with each answered entry expecting the digest of the request that was actually made: what
    /// to store after a run that was reviewed and found right.
    /// </summary>
    public Transcript Recorded()
    {
        IReadOnlyList<ModelRequest> requests = Requests;
        return new Transcript(
            Transcript.Seed,
            [.. Transcript.Entries.Select((entry, index) => index < requests.Count ? entry with { ExpectRequestDigest = ModelCodec.RequestDigest(requests[index]) } : entry)]);
    }
}
